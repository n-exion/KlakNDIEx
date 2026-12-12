# AURA receiver check

Use Unity with Android Build Support, SDK, NDK and OpenJDK. We tested
6000.7.0f1 with Vulkan on XREAL AURA. Open a project copy if Unity needs to
upgrade it. Switch to Android and select **KlakNDI/Build AURA Receiver APK**.
The build uses only Assets/AuraReceiver.unity and has its own application ID.

Connect the headset by USB and put the Mac and headset on the same LAN.
From the project root on macOS, run

```sh
adb -d install -r Build/AuraReceiver.apk
python3 Tests/Android/send_probe.py --seconds 90
```

Launch AURA Receiver. The probe sends moving 1920×1080 color bars at
60 fps with 48 kHz stereo tones (440 Hz left, 660 Hz right). The app
selects the probe automatically. For other streams use the source menu.
If discovery fails, enter the Mac's LAN IPv4 address using ASCII digits
and periods and tap **Find IP**. Red text indicates an invalid address.
If the sender restarts and the image freezes, relaunch the receiver and
repeat the IP search.

The app targets 72 fps and requests 48 kHz audio. Queue 4 allows up to
four pending frames during short bursts. It never waits to fill the queue.
Queue 2 limits the backlog further. Latest discards older frames to
prioritize freshness. All three modes in this APK use 90 ms of audio
pre-roll. Package defaults remain Latest and 50 ms.

Run `adb -d logcat -s Unity | grep AURA` to inspect two-second samples.
App measures Unity updates. Video counts decoded frames. Skipped counts
frames discarded by the receiver loop. Silent counts all-zero DSP blocks.
Exclude startup and sender shutdown. Divide total decoded frames by total
elapsed seconds for the average. These counters do not measure end-to-end
latency, physical audio output or the resolution of the XR window.

## Latency measurement

Use the receiver APK above and one USB-connected Android device. Launch
a fresh instance of AURA Receiver first, then run on the Mac

```sh
python3 -B Tests/Android/latency.py results --seconds 95
```

Choose a new folder for each run. Use Find IP if needed, then leave the
queue selection unchanged. Keep the output at 48 kHz. The audio contains
quiet pulses, so the on-screen frequency estimate will change. Stop the
app between runs. To recalculate, use
`python3 -B Tests/Android/latency.py results --report-only`.

The sender paces frames at 60 Hz, stamps each NDI send call separately
and identifies video frames by metadata. Every sixth frame carries the
same 16-bit ID in stereo PCM. The right channel clocks the left channel's
sign bits. The first pulse identifies the beginning of the audio packet.
USB carries logs and clock probes only. The script temporarily reverses
device TCP port 38672 to a loopback server on the Mac. Each two-second
window contributes the fastest clock exchange. Interpolation between
midpoints compensates for clock drift. Link asymmetry introduces timing
uncertainty. The paired A/V comparison cancels the common clock offset.

After five seconds of warm-up the report covers up to 60 seconds.
Missing IDs remain blank in latency.csv. All delay columns are in ms.

- video_ms ends in LateUpdate after the decoder submits the texture.
- audio_callback_ms ends when the DSP meter receives the marked block.
- audio_sample_ms adds the marker's sample position within that block.
- audio_minus_video_ms compares matching IDs from a common send origin.
  Positive values indicate later audio. send_gap_ms is the interval
  between the two host send calls.

These measurements exclude display scanout and downstream audio playback.

## Compare audio strategies

Build and install the APK, connect one AURA over USB and put the Mac and
headset on the same LAN. Supply the Mac's LAN IPv4 address. For example,
if the Mac uses en0, run from the repository root

```sh
python3 -B Tests/Android/compare_audio.py results-audio "$(ipconfig getifaddr en0)" baseline short small adaptive
```

Use a new output folder. The script starts and stops the sample app for
each trial and checks the effective settings reported by Unity. Each run
includes discovery and warm-up before a measurement window of up to 60 s.
Check the recorded duration and marker count in summary.csv. To repeat
trials, list the profiles again, ideally in reverse order.

| Profile | Minimum (ms) | DSP frames | Adaptive |
| --- | ---: | ---: | --- |
| baseline | 90 | 1024 | off |
| short | 25 | 1024 | off |
| small | 25 | 512 | off |
| adaptive | 25 | 512 | on |
| medium | 50 | 512 | off |
| balanced | 50 | 512 | on |

Queue 4, 48 kHz stereo and the 1080p60 source stay constant.
The APK accepts Android intent extras auraHost (IPv4 string), auraPreRoll
(int), auraDSP (int, 256/512/1024), and auraAdaptive (boolean). They
apply only to this launch. The default launch uses the baseline profile.

Target min/max are snapshots taken every two seconds. Silent time is
the sum of all-zero DSP block durations inside the measurement window
during the continuous test tone. This metric misses partial blocks and
artifacts occurring downstream. The A/V comparison uses matched IDs only.

To isolate buffer behavior from Wi-Fi changes, run the deterministic
simulation with `dotnet run --project Tests/Audio -- --simulate`. It uses
the same six settings at 48 kHz with 800-sample packets. Every two seconds
it holds incoming audio for 0, 50 or 70 ms and then releases the backlog
in order. Reported delays are means for the first sample of each nonsilent
block over the last 59 seconds of a 60-second simulation. They exclude
NDI transport, the Unity mixer and the device output path.
