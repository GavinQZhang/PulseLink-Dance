"""Build three local, metronome-only practice sessions. No downloads, ML or external packages."""
import array
import hashlib
import json
import math
import struct
import sys
import wave
from pathlib import Path

ROOT = Path(__file__).resolve().parent
RES = ROOT / "Unity/PulseLink/Assets/PulseLink/Resources"
FPS, RATE = 30, 24000
# Tuples are eighth turns anticlockwise from screen right.
SESSIONS = [
    ("pulse", "初见 · 四向", 90, [0, 2, 4, 6, 2, 0, 6, 4]),
    ("orbit", "环游 · 八向", 100, [1, 2, 3, 4, 5, 6, 7, 0]),
    ("prism", "棱镜 · 交错", 120, [0, 3, 6, 1, 4, 7, 2, 5]),
]


def save(path, obj):
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps(obj, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")


def click_track(path, seconds, beat):
    """A short decaying transient to mark time. No sampled recordings."""
    audio = array.array('h', [0]) * round(seconds * RATE)
    for i in range(round(seconds / beat)):
        base = round(i * beat * RATE)
        for k in range(480):
            audio[base + k] = int((11500 if i % 2 == 0 else 5600) *
                                  math.sin(k * 0.32) * math.exp(-k / 86))
    if sys.byteorder != "little":
        audio.byteswap()
    with wave.open(str(path), "wb") as f:
        f.setparams((1, 2, RATE, 0, 'NONE', 'PCM'))
        f.writeframes(audio.tobytes())


def pose(t, beat, notes):
    phase = math.pi * t / beat
    near = min(notes, key=lambda n: abs(n["time"] - t))
    d = (t - near["time"]) / .40
    travel = .188 * math.sin(math.pi*d) * math.cos(math.pi*d/2) if abs(d) < 1 else 0
    # In camera space, screen right points along negative world X.
    x, y = .34 + near["x"] * travel, -.185 + near["y"] * travel
    elbow = math.acos(max(-1, min(1, (x*x + y*y - .30**2 - .29**2) / (2*.30*.29))))
    upper = math.atan2(y,x) - math.atan2(.29 * math.sin(elbow), .30 + .29 * math.cos(elbow))
    angles = [0.] * 24
    angles[16], angles[18] = -upper, -elbow
    angles[17], angles[19] = -1.10 + .35*math.sin(phase), .86 + .31*math.cos(phase)
    angles[15] = .14*math.cos(phase)
    angles[1], angles[2] = -.12 + .09*math.sin(phase), .12 + .09*math.sin(phase)
    angles[4], angles[5] = .10 - .19*math.sin(phase), -.10 - .19*math.sin(phase)
    frame = [.046*math.sin(phase), .95 + .014*(1-math.cos(2*phase)), 0.]
    for a in angles:
        frame.extend((0., 0., math.sin(a/2), math.cos(a/2)))
    return struct.pack("<99f", *frame)


def create(index, name, title, bpm, sequence):
    beat = 60/bpm
    frames = round(48*beat*FPS)
    folder = ROOT / "SongLibrary" / name
    folder.mkdir(parents=True, exist_ok=True)
    notes = []
    for i in range(22):
        t = (4+2*i)*beat
        a = sequence[i % len(sequence)] * math.pi / 4
        notes.append(dict(time=round(t,6), start=round(t-.16,6), end=round(t+.16,6),
                          x=round(math.cos(a),7), y=round(math.sin(a),7), speed=1.45, clarity=1))
    raw = struct.pack("<4sii",b"EDG1",frames,FPS) + b"".join(pose(i/FPS,beat,notes) for i in range(frames))
    (folder / "practice.edg").write_bytes(raw)
    click_track(folder / "clock.wav",frames/FPS,beat)
    counts = []
    for level, stride in enumerate([4,2,1]):
        chosen = notes[::stride]
        counts.append(len(chosen))
        chart = dict(schema=2, difficulty=level, wrist=20, frames=frames, fps=FPS,
                     song=name, camera="orthographic-root-xz-v1",
                     motionHash=hashlib.sha256(raw).hexdigest(), notes=chosen)
        save(RES / "DanceCharts" / f"{name}-{level}.json", chart)
    return dict(id=name,title=title,artist="PulseLink",genre="节拍练习",audio_file=f"{name}/clock.wav",
                motion_file=f"{name}/practice.edg",duration=frames/FPS,bpm=bpm,songDifficulty=index,
                stageStyle=index,counts=counts,sparse=False)


if __name__ == "__main__":
    catalog = dict(schema=1,tracks=[create(i,*s) for i,s in enumerate(SESSIONS)])
    save(RES / "DanceCatalog.json",catalog)
    print("Built 3 local practice sessions and 9 charts.")

