// Copy to Assets/Editor in an isolated project copy. Run in a graphics-enabled
// Apple silicon Unity editor with -batchmode -force-metal -executeMethod MetalCheck.Run -quit.
using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Klak.Ndi;
using Klak.Ndi.Interop;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Experimental.Rendering;

public static class MetalCheck
{
    public static void Run()
    {
        Debug.Log($"MetalCheck GPU={SystemInfo.graphicsDeviceName} vendor={SystemInfo.graphicsDeviceVendor} api={SystemInfo.graphicsDeviceType}");
        if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Metal ||
            SystemInfo.graphicsDeviceVendor != "Apple" || !SystemInfo.supportsAsyncGPUReadback)
            throw new Exception("Apple Metal with GPU readback required");
        var name = "KlakNDI-Metal-" + Guid.NewGuid().ToString("N");
        using var sender = Send.Create(name);
        if (sender == null || sender.IsInvalid) throw new Exception("No NDI sender");
        string source = null;
        for (int i = 0; i < 200 && source == null; i++)
        {
            source = NdiFinder.sourceNames.FirstOrDefault(s => s.EndsWith("(" + name + ")"));
            if (source == null) Thread.Sleep(50);
        }
        if (source == null) throw new Exception("No local NDI source");
        var go = new GameObject("Metal receive test");
        try
        {
            var receiver = go.AddComponent<NdiReceiver>();
            receiver.SetResources(AssetDatabase.LoadAssetAtPath<NdiResources>(
                "Packages/jp.keijiro.klak.ndi/Runtime/Resource/NdiResources.asset"));
            receiver.ndiName = source;
            receiver.videoQueueTolerance = 4;
            receiver.SendMessage("Update");
            Check(sender, receiver, 1280, 720, 32);
            Check(sender, receiver, 1920, 1080, 120);
            Check(sender, receiver, 1280, 720, 32);
            Debug.Log("MetalCheck PASS");
        }
        finally { UnityEngine.Object.DestroyImmediate(go); }
    }

    static void Check(Send sender, NdiReceiver receiver, int width, int height, int count)
    {
        var pattern = new byte[width * height * 2];
        // The default Metal target may be BGRA sRGB without ReadPixels support.
        const GraphicsFormat format = GraphicsFormat.R8G8B8A8_UNorm;
        if (!SystemInfo.IsFormatSupported(format, GraphicsFormatUsage.ReadPixels))
            throw new Exception("No RGBA readback support");
        var staging = RenderTexture.GetTemporary(width, height, 0, format);
        var pin = GCHandle.Alloc(pattern, GCHandleType.Pinned);
        var frame = new VideoFrame {
            Width = width, Height = height, FourCC = FourCC.UYVY,
            FrameRateN = 60, FrameRateD = 1, AspectRatio = (float)width / height,
            FrameFormat = FrameFormat.Progressive, Timecode = long.MaxValue,
            Data = pin.AddrOfPinnedObject(), LineStride = width * 2
        };
        var requests = new AsyncGPUReadbackRequest[8];
        var expected = new bool[8];
        int checkedFrames = 0, light = 0, attempts = 0;
        try
        {
            while (checkedFrames < count && attempts++ < count + 300)
            {
                var white = attempts % 2 == 0;
                for (var j = 0; j < pattern.Length; j += 2)
                {
                    pattern[j] = 128;
                    pattern[j+1] = (byte)(white ? 235 : 16);
                }
                frame.Metadata = Marshal.StringToHGlobalAnsi(white ? "<white/>" : "<black/>");
                try { sender.SendVideo(frame); }
                finally { Marshal.FreeHGlobal(frame.Metadata); }
                var before = receiver.decodedFrameCount;
                Thread.Sleep(2);
                receiver.SendMessage("Update");
                if (receiver.decodedFrameCount == before || receiver.texture.width != width) continue;
                if (receiver.texture.height != height ||
                    (receiver.metadata != "<white/>" && receiver.metadata != "<black/>"))
                    throw new Exception("Unexpected dimensions or metadata");
                var slot = checkedFrames++ % requests.Length;
                expected[slot] = receiver.metadata == "<white/>";
                if (expected[slot]) light++;
                Graphics.Blit(receiver.texture, staging);
                requests[slot] = AsyncGPUReadback.Request(staging, 0);
                if (slot != requests.Length - 1) continue;
                AsyncGPUReadback.WaitAllRequests();
                for (int i = 0; i < requests.Length; i++)
                {
                    if (requests[i].hasError) throw new Exception("GPU readback failed");
                    var pixels = requests[i].GetData<Color32>();
                    if (pixels.Length != width * height)
                        throw new Exception("Incorrect readback size");
                    for (int y = 0; y < height; y++)
                    for (int x = 0; x < width; x += 32)
                    {
                        var c = pixels[y * width + x];
                        if (expected[i] ? Math.Min(c.r, Math.Min(c.g, c.b)) < 220
                                        : Math.Max(c.r, Math.Max(c.g, c.b)) > 35)
                            throw new Exception($"Unexpected RGB at {x},{y}: {c} white={expected[i]}");
                    }
                }
            }
            Debug.Log($"MetalCheck {width}x{height}: checked={checkedFrames} white={light} sent={attempts}");
            if (checkedFrames != count || light == 0 || light == count)
                throw new Exception("Incomplete Metal check");
        }
        finally
        {
            pin.Free();
            RenderTexture.ReleaseTemporary(staging);
        }
    }
}
