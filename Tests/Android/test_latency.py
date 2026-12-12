import csv
from pathlib import Path
import shutil
import tempfile
import unittest

from latency import report, receiver_pid
from unittest.mock import patch, Mock


class TimingTest(unittest.TestCase):
    def test_missing_pid(self):
        with patch("latency.subprocess.run", return_value=Mock(
                returncode=1, stdout="", stderr="")), patch("latency.time.sleep"):
            with self.assertRaisesRegex(RuntimeError, "did not start"):
                receiver_pid(["adb", "-d"])

    def test_drift_and_missing_video(self):
        folder = Path(tempfile.mkdtemp())
        try:
            # Device has a 7s offset and 50 ppm drift. Ignore slow pings.
            with (folder / "clock.log").open("w") as clock:
                for t in range(1000000, 14000000, 2000000):
                    d = t + 7000000 + t // 20000
                    clock.write(f"C {t-100} {d} {t+100}\n")
                    clock.write(f"C {t} {d} {t+30000}\n")
            with (folder / "sender.log").open("w") as sender, \
                    (folder / "device.log").open("w") as device:
                # One startup and two in-window silent callbacks.
                for t in (9000000, 14000000, 18000000):
                    device.write(f"AURAT Silent {t} 512\n")
                for t, target in ((14000000, 25), (16000000, 40)):
                    device.write(f"AURAT Config {t} rate=48000 dsp=512 buffers=4 "
                                 f"pre=25 adaptive=True target={target}\n")
                for i in range(720):
                    t = 1000000 + round(i * 1000000 / 60)
                    d = t + 7000000 + t // 20000
                    sender.write(f"S {i} {t} {t+1000}\n")
                    if i != 306:
                        device.write(f"AURAT V {i} {d+40000}\n")
                    if i % 6 == 0:
                        device.write(f"AURAT A {i} {d+101000} 480\n")
            metrics = report(folder)
            self.assertEqual(metrics["silent_blocks"], 2)
            self.assertEqual(metrics["silent_ms"], 21.33)
            self.assertEqual(metrics["target_min"], 25)
            self.assertEqual(metrics["target_max"], 40)
            with (folder / "latency.csv").open() as f:
                rows = {int(r["frame"]): r for r in csv.DictReader(f)}
            self.assertEqual(rows[306]["audio_minus_video_ms"], "")
            self.assertEqual(float(rows[312]["video_ms"]), 40)
            self.assertEqual(float(rows[312]["audio_callback_ms"]), 100)
            self.assertEqual(float(rows[312]["audio_sample_ms"]), 110)
            self.assertEqual(float(rows[312]["audio_minus_video_ms"]), 71)
            log = folder / "device.log"
            original = log.read_text()
            for invalid, message in (
                (original + "AURAT Overflow 4\n", "overflow"),
                (original + "AURAT A 312 999999 0\n", "Duplicate"),
                (original.replace("AURAT Config", "missing"), "No AURAT Config")):
                log.write_text(invalid)
                with self.assertRaisesRegex(ValueError, message):
                    report(folder)
        finally:
            shutil.rmtree(folder)


if __name__ == "__main__":
    unittest.main()
