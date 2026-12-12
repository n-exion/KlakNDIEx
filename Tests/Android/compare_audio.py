"""Run one or more AURA audio trials, keeping video at Queue 4."""
import argparse
from contextlib import contextmanager
import csv
import json
import os
import shutil
import tempfile
from ipaddress import IPv4Address
from pathlib import Path
import subprocess
import time

from latency import record, report

PROFILES = {
    "baseline": (90, 1024, False),
    "short": (25, 1024, False),
    "small": (25, 512, False),
    "adaptive": (25, 512, True),
    "medium": (50, 512, False),
    "balanced": (50, 512, True),
    "compact": (25, 256, True),
    "lean": (15, 256, True),
    "fast": (15, 256, False),
    "moderate": (35, 256, False),
}
PACKAGE = "com.nexion.klakndi.auratest"


@contextmanager
def sender_config(host, single_nic):
    # The SDK can load its configuration once per process. Keep all trials
    # within a single invocation on the same sender configuration.
    if not single_nic:
        yield
        return
    previous = os.environ.get("NDI_CONFIG_DIR")
    folder = Path(tempfile.mkdtemp(prefix="AuraNDI"))
    try:
        data = {"ndi": {"adapters": {"allowed": [str(host)]}}}
        (folder / "ndi-config.v1.json").write_text(json.dumps(data))
        os.environ["NDI_CONFIG_DIR"] = str(folder)
        yield
    finally:
        if previous is None:
            os.environ.pop("NDI_CONFIG_DIR", None)
        else:
            os.environ["NDI_CONFIG_DIR"] = previous
        shutil.rmtree(folder)


def trial(folder, host, profile, seconds, duration=60):
    wifi = profile.startswith("wifi-")
    requested = PROFILES[profile.removeprefix("wifi-")]
    pre, dsp, adaptive = requested
    adb = ["adb", "-d", "shell", "am"]
    folder.mkdir()
    print(f"Starting {profile}", flush=True)
    subprocess.run(adb + ["start", "-S", "-n", PACKAGE + "/com.unity3d.player.UnityPlayerGameActivity",
                          "--es", "auraHost", str(host), "--ei", "auraPreRoll", str(pre),
                          "--ez", "auraWifi", str(wifi).lower(),
                          "--ei", "auraDSP", str(dsp), "--ez", "auraAdaptive", str(adaptive).lower()],
                   check=True)
    try:
        time.sleep(2)
        record(folder, seconds)
    finally:
        subprocess.run(adb + ["force-stop", PACKAGE], check=True)
    result = report(folder, duration=duration)
    if result.get("wifi", "False") != str(wifi):
        raise ValueError(f"Wi-Fi lock mismatch. Requested {wifi}, got {result.get('wifi')}")
    actual = (int(result["pre"]), int(result["dsp"]), result["adaptive"] == "True")
    if actual != requested:
        raise ValueError(f"Requested {requested}, device used {actual}")
    return dict(profile=profile, **result)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("folder", type=Path)
    parser.add_argument("host", type=IPv4Address)
    choices = list(PROFILES) + ["wifi-" + p for p in PROFILES]
    parser.add_argument("profiles", nargs="+", choices=choices)
    parser.add_argument("--duration", type=int, default=60, choices=range(5, 601), metavar="5-600")
    parser.add_argument("--seconds", type=int, default=76, choices=range(15, 1093), metavar="15-1092")
    parser.add_argument("--single-nic", action="store_true",
                        help="Use only the supplied host address for the test sender")
    args = parser.parse_args()
    args.folder.mkdir()
    with sender_config(args.host, args.single_nic), (args.folder / "summary.csv").open(
            "x", newline="") as out:
        for index, profile in enumerate(args.profiles):
            result = trial(args.folder / f"{index+1}-{profile}", args.host, profile, args.seconds, args.duration)
            result["single_nic"] = args.single_nic
            if index == 0:
                writer = csv.DictWriter(out, fieldnames=list(result))
                writer.writeheader()
            writer.writerow(result)
            out.flush()
