// Run with dotnet run --project Tests/Audio
// CSV experiment: dotnet run --project Tests/Audio -- --simulate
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

    static void CheckAdaptive(AudioFrame frame)
    {
        var buffer = new AudioBuffer(frame);
        var output = new float[960];
        void Read(bool playing, bool adaptive = true)
        {
            Array.Clear(output);
            buffer.Read(output, 2, 48000, 25, adaptive);
            Check(output[0] == (playing ? 0.25f : 0) &&
                  output[^1] == (playing ? 0.75f : 0), "Adaptive stereo output");
        }

        // Waiting at startup is not starvation.
        buffer.Write(frame);
        buffer.Write(frame);
        for (var i = 0; i < 150; i++) Read(false);
        Check(buffer.TargetMs == 25, "Adaptive floor during startup");
        buffer.Write(frame);
        Read(true);
        Read(true);
        Read(false); // No more packets and insufficient interpolation room.
        for (var i = 0; i < 3; i++) buffer.Write(frame);
        Read(false);
        Check(buffer.TargetMs == 40, "Raise reserve after starvation");
        buffer.Write(frame);
        Read(true);
        for (var i = 0; i < 100; i++)
        {
            buffer.Write(frame);
            Read(true);
        }
        Check(buffer.TargetMs == 38, "Slow recovery after a stable second");
        buffer.Write(frame);
        Read(true, false);
        Check(buffer.TargetMs == 25, "Disabling adaptation drops its reserve");

        // A short gap leaves 60 samples of headroom without an underrun.
        buffer = new AudioBuffer(frame);
        frame.Samples = 500;
        for (var i = 0; i < 3; i++) buffer.Write(frame);
        for (var i = 0; i < 3; i++) Read(true);
        frame.Samples = 480;
        for (var i = 0; i < 98; i++)
        {
            buffer.Write(frame);
            Read(true);
        }
        Check(buffer.TargetMs == 30, "Raise reserve after a near miss");
    }

    static void CheckAdaptiveBoundaries(AudioFrame frame)
    {
        var buffer = new AudioBuffer(frame);
        var output = new float[960];
        for (var i = 0; i < 3; i++) buffer.Write(frame);
        buffer.Read(output, 2, 48000, 25, true);
        for (var i = 0; i < 99; i++)
        {
            buffer.Write(frame);
            buffer.Read(output, 2, 48000, 25, true);
        }
        buffer.Write(frame);
        buffer.Read(new float[2880], 2, 48000, 25, true);
        Check(buffer.TargetMs == 40, "One reserve increase on the window boundary");
        for (var i = 0; i < 31; i++) buffer.Write(frame);
        Array.Clear(output);
        buffer.Read(output, 2, 48000, 25, true);
        Check(buffer.TargetMs == 25 && output[0] == 0, "Overflow clears the reserve");

        var resampled = new float[882];
        for (int i = 0; i < 3; i++) buffer.Write(frame);
        for (int i = 0; i < 200; i++)
        {
            Array.Clear(resampled);
            buffer.Read(resampled, 2, 44100, 25, true);
            Check(resampled[0] == 0.25f && resampled[^1] == 0.75f &&
                  buffer.TargetMs == 25, "Stable adaptive 48 to 44.1 kHz playback");
            buffer.Write(frame);
        }
    }

    static void CheckMarkers()
    {
        // Cover gain changes and every possible offset within a 256-frame block.
        for (int offset = 0; offset < 256; offset++)
        {
            var decoder = new AuraMarkerDecoder();
            var gain = offset % 2 == 0 ? 1f : 0.15f;
            int start = 4096 + offset, found = 0;
            const int id = 2340;
            for (int i = 0; i < start + 600; i++)
            {
                int j = i - start;
                float l = 0, r = 0;
                if (i >= 256)
                {
                    l = 0.01f * MathF.Sin(2 * MathF.PI * 440 * i / 48000);
                    r = 0.01f * MathF.Sin(2 * MathF.PI * 660 * i / 48000);
                }
                // The first pulse after the tone establishes the reference peak.
                if (j == -128) r = 0.04f;
                if (j >= 0 && j < 384 && j % 24 < 12)
                {
                    r = 0.04f;
                    l = (id & (1 << (15 - j / 24))) != 0 ? 0.03f : -0.03f;
                }
                if (!decoder.Push(l * gain, r * gain, i / 256, i % 256)) continue;
                found++;
                Check(j == 372 && decoder.Id == id && decoder.Offset == offset &&
                      decoder.Stamp == start / 256, "Marker ID and first pulse timing");
            }
            Check(found == 1, "Exactly one marker after silence, tones and split blocks");
        }
    }

    // Virtual time in 48 kHz samples. Deliver one 800-sample packet per
    // 60 Hz video frame. Every two seconds, hold a packet and any later
    // arrivals until the spike ends, then release them in order.
    static unsafe void Simulate(int spikeMs, int floorMs, int dsp, bool adaptive)
    {
        const int rate = 48000, packet = rate / 60;
        var samples = new float[packet * 2];
        var output = new float[dsp * 2];
        int sent = 0, next = 0, silent = 0, played = 0;
        double delay = 0;
        fixed (float* ptr = samples)
        {
            var frame = new AudioFrame
            {
                SampleRate = rate, Channels = 2, Samples = packet,
                Data = (IntPtr)ptr, ChannelStrideInBytes = packet * sizeof(float)
            };
            var buffer = new AudioBuffer(frame);
            for (var now = 0; now < rate * 60; now += dsp)
            {
                while (next <= now)
                {
                    // The left channel is a sample counter. Reserve zero for silence.
                    for (var i = 0; i < packet; i++) samples[i] = sent + i + 1;
                    buffer.Write(frame);
                    sent += packet;
                    next = sent + (sent % (2 * rate) == 0 ? spikeMs * rate / 1000 : 0);
                }
                Array.Clear(output);
                buffer.Read(output, 2, rate, floorMs, adaptive);
                if (now < rate) continue; // Exclude the first second of startup.
                if (output[0] == 0)
                {
                    silent++;
                    continue;
                }
                played++;
                delay += now - (double)output[0] + 1;
            }
        }
        Check(played > 0, "No audio during simulation");
        var meanMs = delay * 1000 / (rate * (double)played);
        var silentMs = silent * 1000.0 * dsp / rate;
        var mode = adaptive ? "adaptive" : "fixed";
        Console.WriteLine(FormattableString.Invariant(
            $"{spikeMs},{floorMs},{dsp},{mode},{meanMs:F2},{silent},{silentMs:F2}"));
    }

    static unsafe void Main(string[] args)
    {
        if (args.Length == 1 && args[0] == "--simulate")
        {
            Console.WriteLine("spike_ms,floor_ms,dsp_samples,mode,mean_delay_ms,silent_blocks,silent_ms");
            foreach (var spike in new[] { 0, 50, 70 })
            {
                Simulate(spike, 90, 1024, false);
                Simulate(spike, 25, 1024, false);
                Simulate(spike, 25, 512, false);
                Simulate(spike, 25, 512, true);
                Simulate(spike, 50, 512, false);
                Simulate(spike, 50, 512, true);
                Simulate(spike, 25, 256, true);
                Simulate(spike, 15, 256, true);
                Simulate(spike, 15, 256, false);
                Simulate(spike, 35, 256, false);
            }
            return;
        }
        Check(args.Length == 0, "Expected no arguments or --simulate");
        VideoChecks.Run();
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
            CheckAdaptive(frame);
            CheckAdaptiveBoundaries(frame);
            CheckMarkers();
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
