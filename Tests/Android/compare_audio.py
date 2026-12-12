"""Run one or more AURA audio trials, keeping video at Queue 4."""
import argparse
import csv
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
}
PACKAGE = "com.nexion.klakndi.auratest"


def trial(folder, host, profile, seconds):
    pre, dsp, adaptive = PROFILES[profile]
    adb = ["adb", "-d", "shell", "am"]
    folder.mkdir()
    print(f"Starting {profile}", flush=True)
    subprocess.run(adb + ["start", "-S", "-n", PACKAGE + "/com.unity3d.player.UnityPlayerGameActivity",
                          "--es", "auraHost", str(host), "--ei", "auraPreRoll", str(pre),
                          "--ei", "auraDSP", str(dsp), "--ez", "auraAdaptive", str(adaptive).lower()],
                   check=True)
    try:
        time.sleep(2)
        record(folder, seconds)
    finally:
        subprocess.run(adb + ["force-stop", PACKAGE], check=True)
    result = report(folder)
    actual = (int(result["pre"]), int(result["dsp"]), result["adaptive"] == "True")
    if actual != PROFILES[profile]:
        raise ValueError(f"Requested {PROFILES[profile]}, device used {actual}")
    return dict(profile=profile, **result)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("folder", type=Path)
    parser.add_argument("host", type=IPv4Address)
    parser.add_argument("profiles", nargs="+", choices=PROFILES)
    parser.add_argument("--seconds", type=int, default=76, choices=range(15, 1093), metavar="15-1092")
    args = parser.parse_args()
    args.folder.mkdir()
    with (args.folder / "summary.csv").open("x", newline="") as out:
        for index, profile in enumerate(args.profiles):
            result = trial(args.folder / f"{index+1}-{profile}", args.host, profile, args.seconds)
            if index == 0:
                writer = csv.DictWriter(out, fieldnames=list(result))
                writer.writeheader()
            writer.writerow(result)
            out.flush()
