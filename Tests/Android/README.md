# AURA receiver check

Use Unity with Android Build Support, SDK, NDK and OpenJDK. We tested
6000.7.0f1 with Vulkan on XREAL AURA. Open a project copy if Unity needs to
upgrade it. Keep the GameActivity entry point used by the sample manifest and test launcher.
Switch to Android and select **KlakNDI/Build AURA Receiver APK**.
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
| compact | 25 | 256 | on |
| lean | 15 | 256 | on |
| fast | 15 | 256 | off |
| moderate | 35 | 256 | off |

Queue 4, 48 kHz stereo and the 1080p60 source stay constant.
The APK accepts Android intent extras auraHost (IPv4 string), auraPreRoll
(int), auraDSP (int, 256/512/1024), auraAdaptive and auraWifi (booleans). They
apply only to this launch. The default launch uses the baseline profile.

Target min/max are snapshots taken every two seconds. Silent time is
the sum of all-zero DSP block durations inside the measurement window
during the continuous test tone. This metric misses partial blocks and
artifacts occurring downstream. The A/V comparison uses matched IDs only.

To isolate buffer behavior from Wi-Fi changes, run the deterministic
simulation with `dotnet run --project Tests/Audio -- --simulate`. It uses
the same ten settings at 48 kHz with 800-sample packets. Every two seconds
it holds incoming audio for 0, 50 or 70 ms and then releases the backlog
in order. Reported delays are means for the first sample of each nonsilent
block over the last 59 seconds of a 60-second simulation. They exclude
NDI transport, the Unity mixer and the device output path.

## Iterative trials

Run `python3 -B Tests/Android/tune_audio.py trials "$(ipconfig getifaddr en0)"`
to screen profiles in 25-second windows. Use the Mac interface connected
to the same LAN as the device. The script compares the previous adaptive
profile with Android low-latency Wi-Fi enabled and disabled. It tests
smaller DSP blocks, then adjusts pre-roll based on the preceding run.
Any profile can request the Wi-Fi lock via a `wifi-` prefix in
compare_audio.py. Verify low-latency mode separately on the device when
needed. Acquiring a lock alone does not guarantee that the OS activates it.

The screening thresholds are experiment choices. Require at least
59.5 decoded fps, 99.5% audio markers, 98% matched pairs and no more
than 2 ms of silent blocks per second. Among eligible challengers the
script ranks median audio delay first and runs the best challenger and
the control again for 60 seconds each. A latency win requires both trials
to qualify and at least a 1 ms reduction in median audio delay. This is a
practical noise margin. If the control fails, only stability is reported.
The search allows 20 extra seconds per trial for startup and calibration.
Overflow or duplicate audio marker reports invalidate the trial. Inspect the results before using
a profile. These scripts leave the default app and package settings intact.

With several active interfaces on the Mac, add `--single-nic` to either
script to restrict NDI to the specified host address. This runs the sender
with a temporary [NDI configuration](https://docs.ndi.video/all/developing-with-ndi/sdk/platform-considerations)
containing only the [adapter selection](https://docs.ndi.video/all/getting-started/white-paper/nic-selection).
Other custom settings from the user's NDI config are not applied during
this run. The script restores the environment and removes the temporary
folder on exit. Compare with the default in a separate process.

### Reproduce the wired-sender comparison

On a Mac with Ethernet on en0, first use the default sender configuration.
Keep the headset on Wi-Fi for both commands. The second command changes
only the test sender's NDI configuration and repeats the same profile.

```sh
python3 -B Tests/Android/compare_audio.py normal "$(ipconfig getifaddr en0)" adaptive
python3 -B Tests/Android/compare_audio.py wired "$(ipconfig getifaddr en0)" adaptive lean compact --single-nic
```

For normal playback from another application, select the Ethernet adapter
in that sender's NDI settings if supported. Entering an address in Find IP
helps discovery but does not bind media traffic to a single interface.
Use the following command for the compact sample profile, then select the
stream from the dropdown. Set auraPreRoll to 15 for the lean profile.

```sh
adb -d shell am start -S -n com.nexion.klakndi.auratest/com.unity3d.player.UnityPlayerGameActivity \
  --es auraHost "$(ipconfig getifaddr en0)" --ei auraPreRoll 25 --ei auraDSP 256 \
  --ez auraAdaptive true --ez auraWifi false
```

### AURA results, 2026-12-12

Unity 6000.7.0f1, Vulkan, 1080p60 test bars and 48 kHz stereo.
AURA stayed on Wi-Fi. The Mac had active Ethernet and Wi-Fi adapters
on the same subnet. The compact profile was held constant for the
following consecutive 60-second windows. The Android Wi-Fi lock was off.

| Mac sender | Video ms | Audio ms | A−V ms | A−V p95 ms | Silent ms | Decoded frames |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Ethernet only | 13.71 | 33.62 | 22.26 | 29.12 | 0 | 3600/3600 |
| Default, both adapters | 31.49 | 87.92 | 56.49 | 79.11 | 37.33 | 3597/3600 |
| Ethernet only | 14.92 | 34.58 | 21.79 | 29.35 | 0 | 3600/3600 |

Video, audio and paired A−V are medians. The lower 15 ms floor on
Ethernet yielded 33.19 ms median audio delay and 37.33 ms of silence.
Prefer compact on this setup. Results depend on the source, network and
output path. Verify on the intended deployment before changing defaults.
