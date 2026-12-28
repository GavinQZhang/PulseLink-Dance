"""Validate generated assets against the orthographic follow camera, without Unity."""
import hashlib
import json
import math
import struct
import unittest
import wave
from pathlib import Path

BASE = Path(__file__).resolve().parent
RES = BASE / "Unity/PulseLink/Assets/PulseLink/Resources"
CATALOG = json.loads((RES / "DanceCatalog.json").read_text("utf-8"))


def project(frame):
    # Camera tracks X/Z. The left shoulder is at (-.205, rootHeight + .505, 0).
    def roll(j):
        return 2 * math.atan2(frame[5 + 4*j], frame[6 + 4*j])
    a = roll(16)
    b = a + roll(18)
    x = -.205 - .30*math.cos(a) - .29*math.cos(b)
    y = frame[1] + .505 - .30*math.sin(a) - .29*math.sin(b)
    yaw, pitch = math.atan2(.55, 4.8), math.atan2(.53, math.hypot(.55, 4.8))
    return -x*math.cos(yaw), y*math.cos(pitch)-x*math.sin(pitch)*math.sin(yaw)


class Practice(unittest.TestCase):
    def test_all_tracks(self):
        peak, total = 0, 0
        self.assertEqual(len(CATALOG["tracks"]), 3)
        for song in CATALOG["tracks"]:
            raw = (BASE / "SongLibrary" / song["motion_file"]).read_bytes()
            magic, frames, fps = struct.unpack_from("<4sii", raw)
            self.assertEqual((magic, fps, len(raw)), (b"EDG1",30,12+396*frames))
            with wave.open(str(BASE / "SongLibrary" / song["audio_file"])) as audio:
                self.assertAlmostEqual(audio.getnframes()/audio.getframerate(),frames/fps)
            poses = list(struct.iter_unpack("<99f", raw[12:]))
            for pose in poses:
                self.assertTrue(all(map(math.isfinite,pose)))
                for j in range(3,99,4):
                    self.assertAlmostEqual(math.hypot(*pose[j:j+4]), 1, places=5)
            previous = set()
            for level, gap in enumerate([48,32,22]):
                chart = json.loads((RES / "DanceCharts" / f"{song['id']}-{level}.json").read_text("utf-8"))
                self.assertEqual(chart["motionHash"],hashlib.sha256(raw).hexdigest())
                self.assertEqual(chart["frames"],frames)
                times = [n["time"] for n in chart["notes"]]
                self.assertEqual(len(times),song["counts"][level])
                self.assertTrue(previous < set(times))
                self.assertTrue(all((b-a)*fps>=gap-.01 for a,b in zip(times,times[1:])))
                previous = set(times)
                for n in chart["notes"]:
                    self.assertTrue(0 <= n["start"] < n["time"] < n["end"] < frames/fps)
                    x,y = project(poses[round(n["start"]*fps)])
                    u,v = project(poses[round(n["end"]*fps)])
                    length = math.hypot(u-x,v-y)
                    self.assertGreater(length,.22)
                    dot = ((u-x)*n["x"] + (v-y)*n["y"])/length
                    angle = math.degrees(math.acos(min(1,dot)))
                    self.assertLess(angle, 15.5)
                    peak = max(peak,angle)
                    total += 1
        print(f"{total} wrist directions checked, worst error {peak:.2f} degrees")


if __name__ == "__main__":
    unittest.main()

