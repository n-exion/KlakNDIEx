using UnityEngine;
using IntPtr = System.IntPtr;
using Marshal = System.Runtime.InteropServices.Marshal;

namespace Klak.Ndi {

[ExecuteInEditMode]
public sealed partial class NdiReceiver : MonoBehaviour
{
    #region Receiver objects

    Interop.Recv _recv;
    volatile AudioCapture _audio;
    bool _receiveAudio;
    FormatConverter _converter;
    MaterialPropertyBlock _override;

    void PrepareReceiverObjects()
    {
        if (_recv == null) _recv = RecvHelper.TryCreateRecv(ndiName);
        if (_recv != null && _receiveAudio && _audio == null)
            _audio = new AudioCapture(_recv);
        if (_converter == null) _converter = new FormatConverter(_resources);
        if (_override == null) _override = new MaterialPropertyBlock();
    }

    void ReleaseReceiverObjects()
    {
        var audio = _audio;
        _audio = null;
        if (audio != null)
            audio.StopAndDisposeReceiver();
        else
            _recv?.Dispose();
        _recv = null;

        _converter?.Dispose();
        _converter = null;

        // We don't dispose _override because it's reusable.
    }

    #endregion

    #region Receiver implementation

    RenderTexture TryReceiveFrame()
    {
        PrepareReceiverObjects();
        if (_recv == null) return null;

        // Video frame capturing
        var frameOrNull = RecvHelper.TryCaptureVideoFrame
          (_recv, videoQueueTolerance, out var skipped);
        skippedFrameCount += (uint)skipped;
        if (frameOrNull == null) return null;
        var frame = (Interop.VideoFrame)frameOrNull;

        try
        {
            var rt = _converter.Decode
              (frame.Width, frame.Height, Util.HasAlpha(frame.FourCC), frame.Data);
            if (rt != null) decodedFrameCount++;
            metadata = Marshal.PtrToStringAnsi(frame.Metadata);
            return rt;
        }
        finally
        {
            _recv.FreeVideoFrame(frame);
        }
    }

    internal void SetAudioEnabled(bool enabled)
    {
        _receiveAudio = enabled;
        if (!enabled && _audio != null) Restart();
    }

    internal void ReadAudio(float[] data, int channels, int rate)
      => _audio?.Read(data, channels, rate, audioPreRollMs, adaptiveAudioBuffer);

    #endregion

    #region Component state controller

    internal void Restart() => ReleaseReceiverObjects();

    #endregion

    #region MonoBehaviour implementation

    void OnDisable() => ReleaseReceiverObjects();

    void Update()
    {
        var rt = TryReceiveFrame();
        if (rt == null) return;

        // Material property override
        if (targetRenderer != null)
        {
            targetRenderer.GetPropertyBlock(_override);
            _override.SetTexture(targetMaterialProperty, rt);
            targetRenderer.SetPropertyBlock(_override);
        }

        // External texture update
        if (targetTexture != null) Graphics.Blit(rt, targetTexture);
    }

    #endregion
}

} // namespace Klak.Ndi
