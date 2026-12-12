import unittest
import os
import json
from pathlib import Path
from unittest.mock import patch
from compare_audio import sender_config
from contextlib import redirect_stdout
from io import StringIO

from tune_audio import eligible, search


def result(name, seconds, audio, video=70, silent=0):
    return dict(profile=name, seconds=seconds, fps=59.9, markers=250,
                expected=250, pairs=249, silent_ms=silent, Video_p95_ms=video,
                **{"Audio sample_median_ms": audio, "A-V_median_ms": audio - 30,
                   "Audio sample_p95_ms": audio + 8})


class SearchTest(unittest.TestCase):
    def test_isolated_sender_config(self):
        with patch.dict(os.environ, {"NDI_CONFIG_DIR": "original"}):
            with self.assertRaisesRegex(ValueError, "abort trial"):
                with sender_config("192.0.2.7", True):
                    temp = Path(os.environ["NDI_CONFIG_DIR"])
                    cfg = json.loads((temp / "ndi-config.v1.json").read_text())
                    self.assertEqual(cfg["ndi"]["adapters"]["allowed"], ["192.0.2.7"])
                    raise ValueError("abort trial")
            self.assertFalse(temp.exists())
            self.assertEqual(os.environ["NDI_CONFIG_DIR"], "original")

    def test_ignore_missing_data(self):
        good = result("control", 25, 90)
        self.assertTrue(eligible(good))
        for field, value in (("markers", 240), ("pairs", 240), ("silent_ms", 51), ("fps", 59)):
            self.assertFalse(eligible(dict(good, **{field: value})))

    def test_validate_best_stable_candidate(self):
        calls = []

        def run(name, seconds):
            calls.append((name, seconds))
            delay = dict(adaptive=90, compact=65, lean=50, fast=40)
            return result(name, seconds, delay[name.removeprefix("wifi-")],
                          video=30 if name.startswith("wifi-") else 70,
                          silent=120 if name.endswith("fast") else 0)

        with redirect_stdout(StringIO()):
            search(run)
        self.assertEqual(calls[-2:], [("wifi-lean", 60), ("adaptive", 60)])

    def test_bad_wifi_cannot_win_by_video_alone(self):
        calls = []

        def run(name, seconds):
            calls.append(name)
            wifi = name.startswith("wifi-")
            return result(name, seconds, 50, video=10 if wifi else 70,
                          silent=100 if wifi else 0)

        with redirect_stdout(StringIO()):
            search(run)
        self.assertEqual(calls[2], "compact")

    def test_validation_requires_stable_control_and_margin(self):
        for silence, delay, expected in ((130, 65, "Only compact"), (0, 70.9, "did not"),
                                         (0, 71, "Lower median")):
            def run(name, seconds):
                if name == "adaptive" and seconds == 60:
                    return result(name, seconds, delay, silent=silence)
                return result(name, seconds, 70 if name == "compact" else 90)

            with redirect_stdout(StringIO()) as out:
                search(run)
            self.assertIn(expected, out.getvalue())

    def test_avoid_unstable_profiles(self):
        calls = []

        def run(name, seconds):
            calls.append(name)
            return result(name, seconds, 90, silent=300)

        with redirect_stdout(StringIO()):
            search(run)
        self.assertEqual(calls, ["adaptive", "wifi-adaptive", "compact", "moderate"])


if __name__ == "__main__":
    unittest.main()
