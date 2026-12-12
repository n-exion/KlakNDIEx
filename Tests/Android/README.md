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
