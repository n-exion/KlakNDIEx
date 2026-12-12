using System.Collections.Generic;
using System.Linq;
using System.Net;
using Klak.Ndi;
using UnityEngine;
using UnityEngine.UIElements;

public sealed class AuraReceiverMonitor : MonoBehaviour
{
    NdiReceiver _receiver;
    NdiLowLatencyWifi _wifi;
    bool _requestWifi;
    AuraAudioMeter _meter;
    Image _preview;
    DropdownField _sources;
    Label _stats;
    int _frames, _previousTarget;
    ulong _lastVideo;
    ulong _decoded, _skipped;
    double _start, _nextScan;
    bool _autoSelect = true;

    void OnEnable()
    {
        _previousTarget = Application.targetFrameRate;
        Application.targetFrameRate = 72;
        // Launch options for repeatable trials, scoped to this sample APK.
        var preRoll = 90;
        var dsp = 1024;
        var adaptive = false;
        string address = null;
#if UNITY_ANDROID && !UNITY_EDITOR
        using (var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
        using (var activity = player.GetStatic<AndroidJavaObject>("currentActivity"))
        using (var intent = activity?.Call<AndroidJavaObject>("getIntent"))
        if (intent != null)
        {
            preRoll = intent.Call<int>("getIntExtra", "auraPreRoll", preRoll);
            dsp = intent.Call<int>("getIntExtra", "auraDSP", dsp);
            adaptive = intent.Call<bool>("getBooleanExtra", "auraAdaptive", false);
            _requestWifi = intent.Call<bool>("getBooleanExtra", "auraWifi", false);
            address = intent.Call<string>("getStringExtra", "auraHost");
        }
#endif
        if (dsp != 256 && dsp != 512 && dsp != 1024) dsp = 1024;
        var config = AudioSettings.GetConfiguration();
        if (config.sampleRate != 48000 || config.dspBufferSize != dsp)
        {
            config.sampleRate = 48000;
            config.dspBufferSize = dsp;
            if (!AudioSettings.Reset(config)) Debug.LogWarning("AURA audio reset failed");
        }
        _receiver = GetComponent<NdiReceiver>();
        _receiver.videoQueueTolerance = 4;
        _receiver.audioPreRollMs = preRoll;
        _receiver.adaptiveAudioBuffer = adaptive;
        if (_requestWifi) _wifi = new NdiLowLatencyWifi();
        _meter = GetComponent<AuraAudioMeter>();
        var root = GetComponent<UIDocument>().rootVisualElement;
        root.Clear();
        root.style.backgroundColor = Color.black;
        var bar = new VisualElement();
        bar.style.flexDirection = FlexDirection.Row;
        bar.style.alignItems = Align.Center;
        bar.style.height = 68;
        bar.style.backgroundColor = new Color(0.04f, 0.08f, 0.12f);
        bar.style.paddingLeft = bar.style.paddingRight = 22;
        root.Add(bar);
        _sources = new DropdownField { choices = new List<string>() };
        _sources.style.width = 545;
        _sources.style.fontSize = 23;
        _sources.SetValueWithoutNotify("Select NDI source");
        _sources.RegisterValueChangedCallback(evt =>
        {
            _autoSelect = false;
            _receiver.ndiName = evt.newValue;
        });
        bar.Add(_sources);
        var host = new TextField { maxLength = 15 };
        host.style.width = 240;
        host.style.fontSize = 22;
        if (IPAddress.TryParse(address, out var hint) &&
            hint.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
        {
            host.value = hint.ToString();
            NdiFinder.SetExtraAddress(hint);
        }
        bar.Add(host);
        var find = new Button(() =>
        {
            IPAddress ip = null;
            if (!string.IsNullOrWhiteSpace(host.value) &&
                (!IPAddress.TryParse(host.value, out ip) ||
                 ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork))
            {
                host.style.color = Color.red;
                return;
            }
            host.style.color = StyleKeyword.Null;
            NdiFinder.SetExtraAddress(ip);
            _nextScan = 0;
        }) { text = "Find IP" };
        find.style.fontSize = 22;
        bar.Add(find);
        var queue = new DropdownField(new List<string> { "Latest", "Queue 2", "Queue 4" }, 2);
        queue.style.width = 160;
        queue.style.fontSize = 22;
        queue.RegisterValueChangedCallback(_ => _receiver.videoQueueTolerance = queue.index * 2);
        bar.Add(queue);
        _stats = new Label("Waiting for NDI");
        _stats.style.color = new Color(0.55f, 0.94f, 0.88f);
        _stats.style.fontSize = 20;
        _stats.style.marginLeft = 30;
        bar.Add(_stats);
        _preview = new Image { scaleMode = ScaleMode.ScaleToFit };
        _preview.style.flexGrow = 1;
        _preview.style.minHeight = 0;
        root.Add(_preview);
        _start = Time.realtimeSinceStartupAsDouble;
        _frames = 0;
        _decoded = _receiver.decodedFrameCount;
        _skipped = _receiver.skippedFrameCount;
        Debug.Log($"AURA target=72 display={Screen.currentResolution.refreshRateRatio.value:F2} " +
                  $"window={Screen.width}x{Screen.height} audio={AudioSettings.outputSampleRate} " +
                  $"gpu={SystemInfo.graphicsDeviceName} api={SystemInfo.graphicsDeviceType}");
    }

    void OnApplicationPause(bool paused)
    {
        if (!isActiveAndEnabled || !_requestWifi) return;
        if (paused)
        {
            _wifi?.Dispose();
            _wifi = null;
        }
        else if (_wifi == null) _wifi = new NdiLowLatencyWifi();
    }

    void OnDisable()
    {
        _wifi?.Dispose();
        _wifi = null;
        _meter?.latency.Stop();
        Application.targetFrameRate = _previousTarget;
    }

    void LateUpdate()
    {
        if (_receiver.decodedFrameCount != _lastVideo)
        {
            _lastVideo = _receiver.decodedFrameCount;
            _meter.latency.Video(_receiver.metadata);
        }
        _meter.latency.Flush();
        var now = Time.realtimeSinceStartupAsDouble;
        if (now >= _nextScan)
        {
            _nextScan = now + 2;
            var names = NdiFinder.sourceNames.ToList();
            if (!names.SequenceEqual(_sources.choices)) _sources.choices = names;
            if (_autoSelect)
            {
                var test = names.FirstOrDefault(n => n.EndsWith("(KlakNDI-AURA-1080p60)"));
                if (test != null) _sources.value = test;
            }
        }

        var texture = _receiver.texture;
        if (!ReferenceEquals(texture, _preview.image)) _preview.image = texture;
        _frames++;
        var elapsed = now - _start;
        if (elapsed < 2) return;
        var size = texture == null ? "No video" : $"{texture.width}x{texture.height}";
        var decoded = _receiver.decodedFrameCount - _decoded;
        var skipped = _receiver.skippedFrameCount - _skipped;
        _stats.text = $"{size}    App {_frames / elapsed:F1} fps    Video {decoded / elapsed:F1} fps    {_meter.Sample()}";
        AudioSettings.GetDSPBufferSize(out var block, out var buffers);
        Debug.Log($"AURAT Config {AuraLatency.Now} rate={AudioSettings.outputSampleRate} dsp={block} buffers={buffers} pre={_receiver.audioPreRollMs} adaptive={_receiver.adaptiveAudioBuffer} target={_receiver.audioTargetMs} wifi={_wifi?.isHeld == true}");
        Debug.Log($"AURA {_stats.text}    dt={elapsed:F3} frames={_frames} decoded={decoded} skipped={skipped} queue={_receiver.videoQueueTolerance}");
        _decoded = _receiver.decodedFrameCount;
        _skipped = _receiver.skippedFrameCount;
        _frames = 0;
        _start = now;
    }
}
