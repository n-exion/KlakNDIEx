"""Measure Mac NDI send to Unity LateUpdate and audio DSP on USB AURA."""
import argparse
import csv
from pathlib import Path
import re
import socket
import statistics
import struct
import subprocess
import threading
import time

import send_probe


def clock(server, log, stop):
    server.settimeout(0.5)
    while not stop.is_set():
        try:
            client, _ = server.accept()
            with client:
                client.settimeout(2)
                client.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)
                with client.makefile("rb") as reply:
                    while not stop.is_set():
                        start = time.monotonic_ns() // 1000
                        client.sendall(b"A")
                        data = reply.read(8)
                        end = time.monotonic_ns() // 1000
                        if len(data) != 8:
                            break
                        device, = struct.unpack("<q", data)
                        log.write(f"C {start} {device} {end}\n")
                        stop.wait(0.08)
        except OSError:
            continue


def receiver_pid(adb):
    for _ in range(20):
        proc = subprocess.run(adb + ["shell", "pidof", "com.nexion.klakndi.auratest"],
                              capture_output=True, text=True, timeout=5)
        pid = proc.stdout.strip()
        if proc.returncode == 0 and pid.isdecimal():
            return pid
        if proc.stderr.strip():
            raise RuntimeError(proc.stderr.strip())
        time.sleep(0.25)
    raise RuntimeError("AURA Receiver did not start. Check the installed APK and USB connection.")


def record(folder, seconds):
    adb = ["adb", "-d"]
    pid = receiver_pid(adb)
    with socket.socket() as server, (folder / "device.log").open("x") as device, \
            (folder / "clock.log").open("x", buffering=1) as sync, \
            (folder / "sender.log").open("x", buffering=1) as sender:
        server.bind(("127.0.0.1", 0))
        server.listen(1)
        reverse = adb + ["reverse"]
        host = f"tcp:{server.getsockname()[1]}"
        subprocess.run(reverse + ["--no-rebind", "tcp:38672", host], check=True)
        try:
            proc = subprocess.Popen(adb + ["logcat", "-T", "1", "--pid=" + pid,
                                            "-v", "raw", "Unity:I", "*:S"], stdout=device)
            stop = threading.Event()
            worker = threading.Thread(target=clock, args=(server, sync, stop))
            worker.start()
            try:
                send_probe.run(seconds, sender)
                time.sleep(0.8)
            finally:
                stop.set()
                worker.join()
                proc.terminate()
                proc.wait()
        finally:
            # Unity can restart adb during builds, clearing existing routes.
            routes = subprocess.check_output(reverse + ["--list"], text=True)
            if any(r.split()[-2:] == ["tcp:38672", host] for r in routes.splitlines()):
                subprocess.run(reverse + ["--remove", "tcp:38672"], check=True)


def samples(path):
    for line in path.read_text().splitlines():
        yield tuple(map(int, line.split()[1:]))


def report(folder, warmup=5, duration=60):
    # Select the lowest-RTT exchange per two seconds, then interpolate
    # device-minus-host offset to account for oscillator drift.
    best = {}
    for start, device, end in samples(folder / "clock.log"):
        mid = (start + end) / 2
        key = int(mid // 2_000_000)
        point = (end - start, mid, device - mid)
        if key not in best or point < best[key]:
            best[key] = point
    anchors = list(best.values())
    if len(anchors) < 2:
        raise ValueError("Insufficient USB clock samples")
    video, audio = {}, {}
    silent, configs = [], []
    for line in (folder / "device.log").read_text().splitlines():
        if line.startswith("AURAT Overflow "):
            raise ValueError("DSP event queue overflow. Discard this trial and rerun.")
        if line.startswith("AURAT Silent "):
            silent.append(tuple(map(int, line.split()[2:])))
        if line.startswith("AURAT Config "):
            parts = line.split()
            configs.append((int(parts[2]), dict(kv.split("=") for kv in parts[3:])))
        m = re.search(r"AURAT ([VA]) (\d+) (\d+)(?: (\d+))?", line)
        if not m:
            continue
        kind, idx, stamp, offset = m.groups()
        if kind == "V":
            video[int(idx)] = int(stamp)
        else:
            if int(idx) % 6 != 0:
                continue
            if int(idx) in audio:
                raise ValueError(f"Duplicate audio marker {idx}. Discard this trial.")
            audio[int(idx)] = int(stamp), int(offset)
    sent = list(samples(folder / "sender.log"))
    first = next((v for i, v, a in sent if i in video and i in audio), None)
    if first is None:
        raise ValueError("No paired markers. Check stereo reception and the latency APK.")
    begin = max(anchors[0][1], first) + warmup * 1e6
    finish = min(anchors[-1][1], sent[-1][1], begin + duration * 1e6)
    if finish <= begin:
        raise ValueError("No usable post-warmup interval")
    # Measure silent DSP time over the same wall-clock window as the sends.
    def device_time(t):
        for (_, t0, d0), (_, t1, d1) in zip(anchors, anchors[1:]):
            if t0 <= t <= t1:
                return t + d0 + (d1 - d0) * (t - t0) / (t1 - t0)
        raise ValueError("Missing clock calibration")

    start_us, end_us = device_time(begin), device_time(finish)
    settings = [cfg for t, cfg in configs if start_us <= t < end_us]
    if not settings:
        raise ValueError("No AURAT Config in the measurement window. Check APK version and logs.")
    silence = [frames for t, frames in silent if start_us <= t < end_us]
    series = [[] for _ in range(4)]
    pos = 0
    expected = markers = 0
    with (folder / "latency.csv").open("w", newline="") as out:
        writer = csv.writer(out)
        writer.writerow(["frame", "elapsed_s", "video_ms", "audio_callback_ms",
                         "audio_sample_ms", "audio_minus_video_ms", "send_gap_ms"])
        for i, v, a in sent:
            if not begin <= v < finish:
                continue
            expected += 1
            markers += i % 6 == 0
            while anchors[pos + 1][1] < v:
                pos += 1
            _, t0, d0 = anchors[pos]
            _, t1, d1 = anchors[pos + 1]
            if t1 - t0 > 5e6:
                raise ValueError("Clock gap exceeds five seconds")
            delta = d0 + (d1 - d0) * (v - t0) / (t1 - t0)
            vt = (video[i] - delta - v) / 1000 if i in video else None
            at = sample = gap = None
            if i % 6 == 0 and i in audio:
                stamp, offset = audio[i]
                at = (stamp - delta - a) / 1000
                sample = at + offset / 48
                if vt is not None:
                    # Same content ID, including sender-side serialization.
                    gap = sample + (a - v) / 1000 - vt
            values = [vt, at, sample, gap]
            for column, value in zip(series, values):
                if value is not None:
                    column.append(value)
            writer.writerow([i, round((v - begin) / 1e6, 6),
                             *[round(x, 3) if x is not None else "" for x in values],
                             (a - v) / 1000])
    length = (finish - begin) / 1e6
    print(f"{length:.3f}s, {len(series[0])}/{expected} frames, "
          f"{len(series[0])/length:.2f} fps, {len(series[1])}/{markers} markers")
    print(f"Clock anchors {len(anchors)}, worst selected RTT {max(x[0] for x in anchors)/1000:.3f} ms")
    result = dict(seconds=round(length, 3), fps=round(len(series[0]) / length, 2),
                  markers=len(series[1]), expected=markers, pairs=len(series[3]),
                  max_rtt_ms=max(x[0] for x in anchors) / 1000)
    fields = ["rate", "dsp", "buffers", "pre", "adaptive"]
    if "wifi" in settings[0]:
        fields.append("wifi")
    for field in fields:
        distinct = {cfg[field] for cfg in settings}
        if len(distinct) != 1:
            raise ValueError(f"{field} changed during recording")
        result[field] = distinct.pop()
    if result["rate"] != "48000":
        raise ValueError("48 kHz audio required")
    targets = [int(cfg["target"]) for cfg in settings]
    result.update(target_min=min(targets), target_max=max(targets),
                  silent_blocks=len(silence), silent_ms=round(sum(silence) / 48, 2))
    print(f"Wi-Fi lock {result.get('wifi', 'n/a')} DSP {result['dsp']} pre {result['pre']} adaptive {result['adaptive']} "
          f"target {min(targets)}-{max(targets)} ms, silent {len(silence)} blocks "
          f"({result['silent_ms']} ms)")
    for name, values in zip(("Video", "Audio callback", "Audio sample", "A-V"), series):
        if len(values) < 2:
            raise ValueError(f"Insufficient {name} samples")
        p95 = statistics.quantiles(values, n=100, method="inclusive")[94]
        result[name + "_median_ms"] = round(statistics.median(values), 2)
        result[name + "_p95_ms"] = round(p95, 2)
        print(f"{name} n={len(values)} median={statistics.median(values):.2f} "
              f"p95={p95:.2f} mean={statistics.mean(values):.2f} ms")
    return result


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("folder", type=Path)
    parser.add_argument("--seconds", type=int, default=90, choices=range(10, 1093), metavar="10-1092")
    parser.add_argument("--report-only", action="store_true")
    args = parser.parse_args()
    if not args.report_only:
        args.folder.mkdir()
        record(args.folder, args.seconds)
    report(args.folder)
