# PulseLink developer guide

## Build and run

Use Python 3.10+ at the repository root. Run `python generate_practice.py` before starting Unity. It writes only the three named practice directories, their nine charts and the catalog. Back up any custom edits to these generated files before rerunning. The practice generator requires no network, weights or audio library.

Open `Unity/PulseLink` in Unity 6000.3.27f1, choose the **PulseLinkDance** scene and press Play. For a Windows x64 standalone player, install Windows Build Support and run `Rebuild-Game.ps1 -UnityPath "…\Editor\Unity.exe"`. A build uses the Mono scripting backend. Keep the player under Game/ beside Phone/ and SongLibrary/ so root discovery works. Use `--trackpad` to start in local input mode. The older PulseLink scene and migration helpers are retained for reference.

## One timing contract

`DanceGame.Position` is the music sample cursor divided by the sample rate. DanceStage interpolates root translation and 24 joint rotations at that position. Scoring takes a time, normalized screen vector (positive Y up) and strength. An accepted gesture consumes one note. The time offset setting adjusts the judgement clock. The energy estimate uses the playback cursor and a selected activity level. No accelerometer samples are required for desktop play.

The iPhone bridge validates its launch token, session id, sequence and age. A new round clears stale inputs. The browser calibrates right/up axes, rejects excessive twist and maps short onset pulses to the screen. Stop the bridge with Ctrl+C. Keep pairing data private. Use only a trusted LAN.

## Data layout

* The index lives in `Unity/PulseLink/Assets/PulseLink/Resources/DanceCatalog.json`. The phone bridge reads this same file.
* Audio and motion paths are relative to SongLibrary/. Use matching-duration mono WAV or Ogg Vorbis and EDG1 files.
* EDG1 uses little-endian values. The 12-byte header is ASCII EDG1, int32 frame count, int32 fps (30). Each 396-byte frame contains 3 float32 root coordinates in metres and 24 local unit quaternions in XYZW order. The demo bind pose is defined in EdgeRig.cs. Retarget before reusing a different rig.
* Each DanceCharts/{id}-{level}.json is schema 2, wrist index 20. SHA-256 binds the chart to its motion file. Note vectors are continuous screen directions. Start and end bracket the peak. Minimum spacing is 48, 32 and 22 frames by level.
* The practice generator solves two-link planar arm angles. The camera follows the root in X/Z. Wrist projection, pose interpolation and input scoring are deliberately separate.

## Checks

```powershell
python generate_practice.py
python test_practice.py
node --test Phone/motion.test.mjs
```

The Python check parses every binary frame, checks quaternion norms, durations, hashes, nested difficulty sets and visible wrist direction. For a built player, run the following with a graphics device and an active audio output.

```powershell
$report = Join-Path $PWD 'Evidence\verification'
$player = Start-Process -FilePath '.\Game\PulseLink Dance.exe' -ArgumentList ('--dance-test "'+$report+'"') -Wait -PassThru
if ($player.ExitCode -ne 0) { throw 'Player verification failed' }
Get-Content (Join-Path $report 'verification.json')
```

This mode drives the tutorial, scoring, pause, restart, projection and result screens. For a separate synthetic sensor test start the bridge and the player in iPhone mode with no phone attached, create Evidence/ and run `node Phone/sensor-e2e.test.mjs`. It controls the running session. Neither automated path certifies physical device feel.

## Contribution checklist

Keep new assets reproducible or include their redistribution terms. Check `git status` for local files. Never add pairing URLs, profiles, keys, phone diagnostics, private songs, motion captures or datasets. Document device tests separately from synthetic replays.
