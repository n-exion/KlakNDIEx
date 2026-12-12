KlakNDI
=======

![gif](https://i.imgur.com/I1ZMSY8.gif)

**KlakNDI** is a Unity plugin that allows for sending and receiving video
streams between multiple devices using [NDI]®.

[NDI]® (Network Device Interface) is a standard developed by [Vizrt] that
enables applications to deliver video streams over a local area network. Please
refer to [ndi.video][NDI] for more information about the technology.

[NDI]: https://ndi.video/
[Vizrt]: https://www.vizrt.com

System Requirements
-------------------

- Unity 2022.3 or later

Desktop platforms:

- Windows: x64, D3D11/D3D12
- macOS: x64 or arm64 (M1), Metal
- Linux: x64, Vulkan

Mobile platforms:

- iOS: arm64, Metal
- Android: arm64, Vulkan/OpenGL ES 3.x

KlakNDI runs without the NDI SDK on most supported platforms, but the iOS
platform requires the SDK for building with Xcode. Please download and install
the NDI SDK for iOS in advance of building.

KlakNDI requires network permissions on Android. Please follow the instruction
in [Android Support section].

[Android Support section]: README.md#android-support

License
-------

The NDI library files are provided under the terms of the [NDI SDK license].
Please review it before using the package in your project.

[NDI SDK license]: http://ndi.link/ndisdk_license

Known Issues and Limitations
----------------------------

- Dimensions of frame images should be multiples of 16x8. This limitation causes
  glitches on several mobile devices when using the Game View capture method.

- Audio is receive-only. Audio and video are buffered independently, so
  sample-accurate A/V synchronization is not guaranteed.

How To Install
--------------

The KlakNDI package (`jp.keijiro.klak.ndi`) can be installed via the "Keijiro"
scoped registry using Package Manager. To add the registry to your project,
please follow [these instructions].

[these instructions]:
  https://gist.github.com/keijiro/f8c7e8ff29bfe63d86b888901b82644c

NDI Sender Component
--------------------

![send](https://user-images.githubusercontent.com/343936/134309035-aa5be91f-098b-4352-a49f-0c2d4f49f5b0.png)

The **NDI Sender** component (`NdiSender`) sends a video stream from a given
video source.

**NDI Name** - Specify the name of the NDI endpoint (only available in the
Camera/Texture capture method).

**Keep Alpha** - Enable this checkbox to make the stream contain the alpha
channel. You can disable it to reduce the bandwidth.

**Capture Method** - Specify how to capture the video source from the following
options:

  - Game View - The sender captures frames from the Game View.
  - Camera - The sender captures frames from a given camera. This method only
    supports URP and HDRP.
  - Texture - The sender captures frames from a texture asset. You can also use
    a render texture with this option.

You can attach metadata using the C# `.metadata` property.

NDI Receiver Component
----------------------

![recv](https://user-images.githubusercontent.com/343936/134309054-8c25ed46-263c-4041-b331-aefc3e0e6107.png)

The **NDI Receiver** component (`NdiReceiver`) receives a video stream and
feeds it to a renderer object or a render texture asset.

**NDI Name** - Specify the name of the NDI source. You can edit the text field
or use the selector to choose a name from currently available NDI sources.

**Target Texture** - The receiver copies the received frames into this render
texture asset.

**Target Renderer** - The receiver overrides a texture property of the given
renderer.

You can extract metadata using the C# `.metadata` property.

When video falls behind, the receiver polls up to ten times per update and
decodes only the newest video frame it found.

Receiving Audio
---------------

Add **Ndi Audio Output** (`NdiAudioOutput`) to the same GameObject as the
receiver. Use a dedicated Audio Source with no clip and an active Audio
Listener in the scene. Enter Play mode and select an NDI source with audio.
Use the Audio Source to control volume and routing. Removing or disabling
Ndi Audio Output stops audio capture and reconnects the video receiver.

Mono input plays on both front channels. For multichannel input, only the
first two channels are used. Mono output averages the pair. Playback starts
when the buffered input before a read reaches the larger of the configured
pre-roll (default 50 ms) and one DSP block plus two interpolation samples.
Set `receiver.audioPreRollMs` at runtime to choose a pre-roll from 10 to
200 ms. A small minimum can leave little audio between packets even on
a stable link. Aligned stereo blocks use direct copies until resampling
introduces fractional positions. The receiver preserves fractional phase
to avoid discontinuities. The fixed mode allows a 40 ms margin above that minimum and adjusts
speed by up to 2% to compensate for clock drift. If the 300 ms buffer
overflows, playback restarts with fresh audio.

Set `receiver.adaptiveAudioBuffer = true` to adapt to network jitter.
The receiver raises the target after an underrun or a near miss and
gradually lowers it during stable playback. The extra reserve is limited
to 65 ms and the combined pre-roll is capped at 200 ms. Playback speed
corrections in this mode are limited to 1% and may affect pitch.
`receiver.audioTargetMs` reports the current target including the DSP
minimum, or zero before the first read. This value excludes transport
and output latency. Start with a conservative minimum on unreliable links.

On Android 10 or newer, you can optionally create a
`Klak.Ndi.NdiLowLatencyWifi` on the main thread for the lifetime of a
foreground playback session. Add `android.permission.WAKE_LOCK` to your
app manifest and call `Dispose()` when playback stops or the app pauses.
`isHeld` reports lock acquisition, not whether network latency improved.
The lock may cost battery life or throughput, so measure on the actual
device. On other platforms this class is a no-op. See the
[Android Wi-Fi API](https://developer.android.com/reference/android/net/wifi/WifiManager#WIFI_MODE_FULL_LOW_LATENCY).

Tips for Scripting
------------------

You can enumerate currently available NDI sources using the NDI Finder class
(`NdiFinder`). See the [Source Selector] example for usage.

[Source Selector]: URP/Assets/Script/SourceSelector.cs

You can instantiate the NDI Sender/Receiver component from a script but at
the same time, you have to set an NDI Resources asset (`NdiResources.asset`).
See the [Sender Benchmark]/[Receiver Benchmark] examples for details.

[Sender Benchmark]: URP/Assets/Script/SenderBenchmark.cs
[Receiver Benchmark]: URP/Assets/Script/ReceiverBenchmark.cs

Android Support
---------------

KlakNDI requires the following permissions when running on Android:

- `android.permission.INTERNET`
- `android.permission.ACCESS_NETWORK_STATE`
- `android.permission.CHANGE_WIFI_MULTICAST_STATE`

You can add them by [overriding the App Manifest]. Please refer to the
[AndroidManifest file] contained in the URP sample.

[overriding the App Manifest]:
  https://docs.unity3d.com/Manual/overriding-android-manifest.html
[AndroidManifest file]: URP/Assets/Plugins/Android/AndroidManifest.xml
