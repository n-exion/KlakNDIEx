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

    static void CheckLargeBlock(AudioFrame frame, int outputRate, int frames)
    {
        var buffer = new AudioBuffer(frame);
        var output = new float[frames * 2];
        for (var cycle = 0; cycle < 2; cycle++)
        {
            // 50 ms is insufficient for this DSP block. Keep it until more arrives.
            for (var i = 0; i < 5; i++) buffer.Write(frame);
            buffer.Read(output, 2, outputRate);
            Check(output[0] == 0, "Wait for a full DSP block");
            for (var i = 0; i < 5; i++) buffer.Write(frame);
            buffer.Read(output, 2, outputRate);
            Check(output[0] == 0.25f && output[^1] == 0.75f,
                  $"Retain pre-roll for {frames} frames at {outputRate} Hz");

            Array.Clear(output);
            buffer.Read(output, 2, outputRate);
            Check(output[0] == 0, "Underrun before re-priming");
        }
    }

    static void CheckStereoWrap(AudioFrame frame, float[] samples, int stride)
    {
        var buffer = new AudioBuffer(frame);
        var output = new float[frame.Samples * 2];
        // The 14,401-frame ring wraps mid-block. Distinct values catch
        // channel swaps and offsets on either side of the split copy.
        for (var block = 0; block < 70; block++)
        {
            for (var i = 0; i < frame.Samples; i++)
            {
                var value = block * frame.Samples + i + 1;
                samples[i] = value;
                samples[stride + i] = -value;
            }
            buffer.Write(frame);
            if (block < 5) continue;
            buffer.Read(output, 2, 48000);
            for (var i = 0; i < frame.Samples; i++)
            {
                var expected = (block - 5) * frame.Samples + i + 1;
                Check(output[i * 2] == expected && output[i * 2 + 1] == -expected,
                      "Stereo continuity across ring wrap");
            }
        }
    }

    static unsafe void Main()
    {
        CaptureChecks.Run(false);
        CaptureChecks.Run(true);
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

            CheckStereoWrap(frame, samples, stride);
            var buffer = new AudioBuffer(frame);
            var output = new float[960];
            Array.Fill(samples, 0.25f, 0, stride);
            Array.Fill(samples, 0.75f, stride, stride);
            var wifi = new AudioBuffer(frame);
            for (var i = 0; i < 8; i++) wifi.Write(frame);
            wifi.Read(output, 2, 48000, 90);
            Check(output[0] == 0, "Wait for 90 ms of audio");
            wifi.Write(frame);
            wifi.Read(output, 2, 48000, 90);
            Check(output[0] == 0.25f && output[^1] == 0.75f, "Start at 90 ms");
            Array.Clear(output);
            CheckLargeBlock(frame, 48000, 4096);
            CheckLargeBlock(frame, 22050, 2048);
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
        Console.WriteLine("Audio capture and buffer checks passed");
    }
}
