"""Bounded AURA search. Screen candidates, then retest against the control."""
import argparse
import csv
from ipaddress import IPv4Address
from pathlib import Path

from compare_audio import sender_config, trial


def eligible(row):
    # Reject missing video, missing timing markers and excessive silence
    # before comparing latency. Missing audio must not win by omission.
    return (row["fps"] >= 59.5 and row["markers"] >= 0.995 * row["expected"]
            and row["pairs"] >= 0.98 * row["expected"]
            and row["silent_ms"] <= 2 * row["seconds"])


def rank(row):
    return (row["Audio sample_median_ms"], abs(row["A-V_median_ms"]),
            row["Audio sample_p95_ms"])


def improves(candidate, control):
    # One millisecond is a practical noise margin, not a significance test.
    return candidate["Audio sample_median_ms"] + 1 <= control["Audio sample_median_ms"]


def search(run):
    control = run("adaptive", 25)
    wifi = run("wifi-adaptive", 25)
    # Use video arrival jitter as an independent indication of batching.
    use_wifi = eligible(wifi) and (
        not eligible(control) or improves(wifi, control)
        or wifi["Video_p95_ms"] < 0.85 * control["Video_p95_ms"])
    prefix = "wifi-" if use_wifi else ""
    print(f"Screening smaller blocks with Wi-Fi lock={use_wifi}", flush=True)
    compact = run(prefix + "compact", 25)
    # Push the lower bound only if the smaller block is stable.
    choice = "lean" if eligible(compact) else "moderate"
    adjusted = run(prefix + choice, 25)
    candidates = [r for r in (wifi, compact, adjusted) if eligible(r)]
    if choice == "lean" and eligible(adjusted) and adjusted["silent_ms"] == 0:
        fixed = run(prefix + "fast", 25)
        if eligible(fixed):
            candidates.append(fixed)
    if not candidates:
        print("No candidate passed the screening criteria.")
        return
    selected = min(candidates, key=rank)["profile"]
    print(f"Validating {selected} and repeating control in reverse order", flush=True)
    final = run(selected, 60)
    baseline = run("adaptive", 60)
    if not eligible(final):
        print("Candidate failed the validation criteria.")
    elif not eligible(baseline):
        print(f"Only {selected} passed validation. No reliable latency comparison.")
    elif improves(final, baseline):
        print(f"Lower median audio delay in validation: {selected}")
    else:
        print("Validation did not establish a lower-latency alternative.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("folder", type=Path)
    parser.add_argument("host", type=IPv4Address)
    parser.add_argument("--single-nic", action="store_true",
                        help="Use only the supplied host address for the test sender")
    args = parser.parse_args()
    args.folder.mkdir()
    with sender_config(args.host, args.single_nic), (args.folder / "summary.csv").open(
            "x", newline="") as out:
        results = []

        def measure(profile, duration):
            entry = args.folder / f"{len(results)+1}-{profile}"
            row = trial(entry, args.host, profile, duration + 20, duration)
            row["single_nic"] = args.single_nic
            writer = csv.DictWriter(out, fieldnames=list(row))
            if not results:
                writer.writeheader()
            writer.writerow(row)
            out.flush()
            if row["seconds"] < duration - 0.01:
                raise ValueError(f"Incomplete window for {profile}")
            results.append(row)
            return row

        search(measure)
