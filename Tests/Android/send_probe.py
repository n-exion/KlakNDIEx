"""Send a moving 1080p60 test pattern with quiet 440/660 Hz stereo on macOS."""

import argparse
import ctypes as c
import math
from pathlib import Path
import time


class Settings(c.Structure):
    _fields_ = [
        ("name", c.c_char_p), ("groups", c.c_char_p),
        ("clock_video", c.c_bool), ("clock_audio", c.c_bool),
    ]


class Video(c.Structure):
    _fields_ = [
        ("width", c.c_int), ("height", c.c_int), ("fourcc", c.c_int),
        ("rate_n", c.c_int), ("rate_d", c.c_int), ("aspect", c.c_float),
        ("format", c.c_int), ("timecode", c.c_int64), ("data", c.c_void_p),
        ("stride", c.c_int), ("metadata", c.c_char_p), ("timestamp", c.c_int64),
    ]


class Audio(c.Structure):
    _fields_ = [
        ("rate", c.c_int), ("channels", c.c_int), ("samples", c.c_int),
        ("timecode", c.c_int64), ("data", c.c_void_p), ("stride", c.c_int),
        ("metadata", c.c_char_p), ("timestamp", c.c_int64),
    ]


def run(seconds, timing=None):
    root = Path(__file__).resolve().parents[2]
    sdk = c.CDLL(str(root / "Packages/jp.keijiro.klak.ndi/Plugin/macOS/libndi.dylib"))

    def bind(name, result, *arguments):
        func = getattr(sdk, "NDIlib_" + name)
        func.restype = result
        func.argtypes = arguments
        return func

    init = bind("initialize", c.c_bool)
    shutdown = bind("destroy", None)
    create = bind("send_create", c.c_void_p, c.POINTER(Settings))
    release = bind("send_destroy", None, c.c_void_p)
    video = bind("send_send_video_v2", None, c.c_void_p, c.POINTER(Video))
    audio = bind("send_send_audio_v2", None, c.c_void_p, c.POINTER(Audio))
    clients = bind("send_get_no_connections", c.c_int, c.c_void_p, c.c_int)

    bars = [(128, 235, 128), (16, 219, 138), (154, 188, 16), (42, 173, 26),
            (214, 78, 230), (102, 63, 240), (240, 32, 118), (128, 16, 128)]
    row = b"".join(bytes([u, y, v, y]) * 120 for u, y, v in bars)
    pixels = c.create_string_buffer(row * 1080)
    base = c.addressof(pixels)
    auto = 2**63 - 1
    frame = Video(1920, 1080, int.from_bytes(b"UYVY", "little"), 60, 1,
                  16 / 9, 1, auto, base, 3840, None, 0)
    # Three 800-sample packets contain whole cycles of both tones.
    pcm = [(c.c_float * 1600)(*(
        0.01 * math.sin(math.tau * hz * (block * 800 + i) / 48000)
        for hz in (440, 660) for i in range(800))) for block in range(3)]
    packets = [Audio(48000, 2, 800, auto, c.addressof(buf), 3200, None, 0)
               for buf in pcm]
    if not init():
        raise RuntimeError("NDI initialization failed")
    sender = create(Settings(b"KlakNDI-AURA-1080p60", None, timing is None, False))
    try:
        if not sender:
            raise RuntimeError("NDI sender creation failed")
        start = time.monotonic()
        marked = (c.c_float * 1600)()
        probe = Audio(48000, 2, 800, auto, c.addressof(marked), 3200, None, 0)
        for i in range(seconds * 60):
            x = i % 120 * 8
            marker = (bytes([128, 16, 128, 16]) * x +
                      bytes([128, 235, 128, 235]) * 8 +
                      bytes([128, 16, 128, 16]) * (952 - x))
            c.memmove(base + 3840 * 850, marker * 130, 3840 * 130)
            packet = packets[i % 3]
            if timing is not None:
                # Marker every 100 ms. A pulse on the right clocks each bit.
                if i % 6 == 0:
                    c.memmove(marked, pcm[i % 3], c.sizeof(marked))
                    for bit in range(16):
                        sign = 1 if i & (1 << (15 - bit)) else -1
                        for j in range(bit * 24, bit * 24 + 12):
                            marked[j] = sign * 0.03
                            marked[800 + j] = 0.04
                    packet = probe
                frame.metadata = f'<aura id="{i}"/>'.encode()
                # Pace before timestamping so NDI's clock wait isn't counted.
                time.sleep(max(0, start + i / 60 - time.monotonic()))
                v = time.monotonic_ns() // 1000
            video(sender, frame)
            if timing is not None:
                a = time.monotonic_ns() // 1000
            audio(sender, packet)
            if timing is not None:
                timing.write(f"S {i} {v} {a}\n")
            if (i + 1) % 300 == 0:
                print(f"{i+1} frames in {time.monotonic()-start:.2f}s, "
                      f"receivers={clients(sender, 0)}", flush=True)
    finally:
        if sender:
            release(sender)
        shutdown()


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--seconds", type=int, default=60)
    run(parser.parse_args().seconds)
