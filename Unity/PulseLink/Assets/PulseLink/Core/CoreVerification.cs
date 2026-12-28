using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace PulseLink.Core
{
    [Serializable]
    public sealed class VerificationResult
    {
        public string name, status, error;
        public long milliseconds;
    }
    [Serializable]
    public sealed class VerificationReport
    {
        public string created;
        public List<VerificationResult> tests = new List<VerificationResult>();
        public int passed, failed, skipped;
    }

    /// <summary>Runs migrated code in the Unity process; no editor-only APIs or generated stand-in algorithms.</summary>
    public static class CoreVerification
    {
        public static async Task<VerificationReport> RunAsync(bool includeNetwork = true)
        {
            var report = new VerificationReport { created = DateTimeOffset.Now.ToString("o") };
            await Run(report, "Judge: perfect/great/good boundaries and score", () => Sync(() =>
            {
                var judge = new Judge(ChartOf(new Note(2, Gesture.SwipeDown), new Note(3, Gesture.SwipeDown), new Note(4, Gesture.SwipeDown), new Note(5, Gesture.SwipeDown)));
                Check(judge.Hit(Gesture.SwipeDown, 2.060)?.Grade == Grade.Perfect, "60 ms");
                Check(judge.Hit(Gesture.SwipeDown, 3.110)?.Grade == Grade.Great, "110 ms");
                Check(judge.Hit(Gesture.SwipeDown, 4.180)?.Grade == Grade.Good, "180 ms");
                Check(judge.Hit(Gesture.SwipeDown, 5.181) == null, "181 ms"); judge.Advance(5.182);
                Check(judge.Score == 2150 && judge.MaxCombo == 3 && judge.Combo == 0 && judge.Resolved == 4, "score/combo");
            })).ConfigureAwait(false);
            await Run(report, "Judge: wrong action, duplicate, nonfinite and expiry", () => Sync(() =>
            {
                var judge = new Judge(ChartOf(new Note(2, Gesture.SwipeRight), new Note(3, Gesture.SwipeUp)));
                Check(judge.Hit(Gesture.SwipeDown, 2) == null, "wrong action"); Check(judge.Hit(Gesture.SwipeRight, double.NaN) == null, "NaN");
                Check(judge.Hit(Gesture.SwipeRight, 2) != null, "correct"); Check(judge.Hit(Gesture.SwipeRight, 2) == null, "duplicate");
                judge.Advance(4); judge.Advance(5); Check(judge.Counts[3] == 1, "expire once");
                Check(judge.Advance(double.NaN).Count == 0, "NaN timeline");
            })).ConfigureAwait(false);
            await Run(report, "Chart: schema, constraints and legacy-compatible JSON roundtrip", () => Sync(() =>
            {
                Chart chart = ChartOf(new Note(2, Gesture.SwipeDown), new Note(3, Gesture.SwipeUp));
                string json = DataJson.ChartToJson(chart); Chart copy = DataJson.ChartFromJson(json);
                Check(copy.Notes.SequenceEqual(chart.Notes) && copy.Title == chart.Title && copy.Difficulty == chart.Difficulty, "roundtrip");
                Check(json.Contains("\"schemaVersion\"") && json.Contains("\"gesture\":") && json.Contains("SwipeDown"), "directional JSON names");
                var fourLanes = ChartOf(new Note(2, Gesture.SwipeDown), new Note(3, Gesture.SwipeRight),
                    new Note(4, Gesture.SwipeLeft), new Note(5, Gesture.SwipeUp));
                string legacy = DataJson.ChartToJson(fourLanes).Replace("SwipeDown", "Swing").Replace("SwipeRight", "TiltLeft")
                    .Replace("SwipeLeft", "TiltRight").Replace("SwipeUp", "Rotate");
                Check(DataJson.ChartFromJson(legacy).Notes.SequenceEqual(fourLanes.Notes), "old chart lane indices preserved");
                Reject(() => ChartOf(new Note(2, Gesture.SwipeDown), new Note(1, Gesture.SwipeUp)).Validate());
                Reject(() => DataJson.ChartFromJson("{\"schemaVersion\":1,\"title\":\"test\",\"duration\":10,\"bpm\":120,\"confidence\":0.8,\"method\":\"test\",\"difficulty\":\"Normal\",\"notes\":[{\"time\":false,\"gesture\":\"Swing\"}]}"));
            })).ConfigureAwait(false);
            await Run(report, "Motion: stable upright calibration required", () => Sync(() =>
            {
                var motion = new MotionRecognizer();
                for (int i = 0; i < 90; i++) motion.Feed(Frame(i * .02, new Vec3(3, 0, 0)));
                Check(!motion.Calibrated, "moving calibration"); motion.BeginCalibration();
                for (int i = 0; i < 90; i++) motion.Feed(Frame(i * .02, gravity: new Vec3(0, 0, 9.81)));
                Check(!motion.Calibrated, "flat calibration"); Check(Calibrated().Calibrated, "upright calibration");
            })).ConfigureAwait(false);
            await Run(report, "Motion: all four swipe axes including calibration roll", () => Sync(() =>
            {
                Check(Calibrated().Feed(Frame(2, new Vec3(0, -10, 0)))?.Gesture == Gesture.SwipeDown, "down");
                Check(Calibrated().Feed(Frame(2, new Vec3(10, 0, 0)))?.Gesture == Gesture.SwipeRight, "right");
                Check(Calibrated().Feed(Frame(2, new Vec3(-10, 0, 0)))?.Gesture == Gesture.SwipeLeft, "left");
                Check(Calibrated().Feed(Frame(2, new Vec3(0, 10, 0)))?.Gesture == Gesture.SwipeUp, "up");
                Vec3 tilted = new Vec3(4.9, 8.5, 0);
                Check(Calibrated(tilted).Feed(Frame(2, new Vec3(5, 8.66, 0), gravity: tilted))?.Gesture == Gesture.SwipeUp, "up with rolled hold");
                Check(Calibrated(tilted).Feed(Frame(2, new Vec3(-8.66, 5, 0), gravity: tilted))?.Gesture == Gesture.SwipeLeft, "left with rolled hold");
            })).ConfigureAwait(false);
            await Run(report, "Motion: ignore braking, missing frames, rotation, diagonal and depth", () => Sync(() =>
            {
                MotionRecognizer motion = Calibrated();
                Check(motion.Feed(Frame(2, new Vec3(10, 0, 0)))?.Gesture == Gesture.SwipeRight, "onset");
                Check(motion.Feed(Frame(2.05, new Vec3(-11, 0, 0))) == null, "opposite braking pulse");
                motion.Feed(Frame(2.07)); motion.Feed(Frame(2.5));
                Check(motion.Feed(Frame(2.52, new Vec3(-11, 0, 0))) == null, "gap is not quiet evidence");
                for (int i = 0; i < 8; i++) motion.Feed(Frame(2.56 + i * .02));
                Check(motion.Feed(Frame(2.73, new Vec3(-10, 0, 0)))?.Gesture == Gesture.SwipeLeft, "quiet rearm");
                motion = Calibrated();
                Check(motion.Feed(Frame(3, gravity: new Vec3(5, 8.4, 0))) == null, "tilt alone not a swipe");
                Check(motion.Feed(Frame(3.02, gyroscope: new Vec3(0, 0, 4))) == null, "rotation alone not a swipe");
                Check(motion.Feed(Frame(3.04, new Vec3(10, 0, 0), new Vec3(0, 0, 4))) == null, "rotation contamination");
                Check(motion.Feed(Frame(3.06, new Vec3(10, 9, 0))) == null, "diagonal");
                Check(motion.Feed(Frame(3.08, new Vec3(7, 0, 12))) == null, "out of plane");
                Check(motion.Feed(Frame(3.07, new Vec3(15, 0, 0))) == null, "old frame");
                Check(motion.Feed(Frame(3.10, new Vec3(double.NaN, 0, 0))) == null, "nonfinite frame");
            })).ConfigureAwait(false);
            await Run(report, "Motion habits: guided diagonal samples improve four-way recognition", () => Sync(VerifyHabitRecognition)).ConfigureAwait(false);
            await Run(report, "Motion habits: reject poor or overlapping samples without a profile", () => Sync(VerifyHabitRejection)).ConfigureAwait(false);
            foreach (double tempo in new[] { 90d, 120d, 150d })
                await Run(report, "Beat analysis: synthetic " + tempo + " BPM", () => Sync(() =>
                {
                    Chart chart = BeatAnalyzer.Analyze(Clicks(tempo), 11025, "clicks", Difficulty.Normal);
                    Check(Math.Abs(chart.Bpm - tempo) < 3, "estimated " + chart.Bpm);
                    Check(chart.Notes.Count > 15, "too few notes");
                    for (int i = 1; i < chart.Notes.Count; i++) Check(chart.Notes[i].Time - chart.Notes[i - 1].Time >= .39, "spacing");
                })).ConfigureAwait(false);
            await Run(report, "Beat analysis: silence/short rejection, manual BPM and difficulty", () => Sync(() =>
            {
                Reject(() => BeatAnalyzer.Analyze(new float[11025 * 10], 11025, "silent", Difficulty.Normal));
                Reject(() => BeatAnalyzer.Analyze(new float[100], 11025, "short", Difficulty.Normal));
                float[] pcm = Clicks(120); Chart easy = BeatAnalyzer.Analyze(pcm, 11025, "easy", Difficulty.Easy);
                Chart normal = BeatAnalyzer.Analyze(pcm, 11025, "normal", Difficulty.Normal, 120);
                Check(easy.Notes.Count < normal.Notes.Count && normal.Bpm == 120, "manual tempo/difficulty");
            })).ConfigureAwait(false);
            await Run(report, "Model beat: reject malformed protocol, timing and downbeats", () => Sync(VerifyModelBeatValidation)).ConfigureAwait(false);
            await Run(report, "Model beat: reject unplayable or poorly distributed results", () => Sync(VerifyModelBeatDistribution)).ConfigureAwait(false);
            await Run(report, "Model beat: difficulty, real beat timestamps and chart scoring", () => Sync(VerifyModelBeatCharts)).ConfigureAwait(false);
            await Run(report, "Model beat: median BPM, downbeat preference and exact clip edges", () => Sync(VerifyModelBeatSelection)).ConfigureAwait(false);
            await Run(report, "Two judges score and resolve the shared chart independently", () => Sync(() =>
            {
                Chart chart = ChartOf(new Note(2, Gesture.SwipeDown), new Note(3, Gesture.SwipeLeft));
                var left = new Judge(chart);
                var right = new Judge(chart);
                left.Hit(Gesture.SwipeDown, 2);
                right.Advance(2.2);
                right.Hit(Gesture.SwipeLeft, 3);
                Check(left.Results[0].Grade == Grade.Perfect && right.Results[0].Grade == Grade.Miss, "same note, independent outcomes");
                Check(left.Results[1] == null && right.Results[1].Grade == Grade.Perfect, "second input did not resolve first player's note");
            })).ConfigureAwait(false);
            if (includeNetwork)
                await Run(report, "UDP v1: two slots, validation, haptics, reservation and reconnect", Network).ConfigureAwait(false);
            else
            {
                report.tests.Add(new VerificationResult { name = "UDP network verification", status = "SKIP", error = "Network explicitly disabled" });
                report.skipped++;
            }
            return report;
        }

        static async Task Run(VerificationReport report, string name, Func<Task> action)
        {
            var watch = Stopwatch.StartNew();
            try { await action().ConfigureAwait(false); report.tests.Add(new VerificationResult { name = name, status = "PASS", milliseconds = watch.ElapsedMilliseconds }); report.passed++; }
            catch (Exception exception) { report.tests.Add(new VerificationResult { name = name, status = "FAIL", milliseconds = watch.ElapsedMilliseconds, error = exception.ToString() }); report.failed++; }
        }
        static Task Sync(Action action) { action(); return Task.CompletedTask; }
        static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }

        static void Reject(Action action)
        {
            bool rejected = false;
            try { action(); } catch (Exception exception) when (exception is InvalidDataException || exception is FormatException || exception is ArgumentException) { rejected = true; }
            Check(rejected, "Invalid input accepted");
        }

        static Chart ChartOf(params Note[] notes) => new Chart("test", 10, 120, .8, "test", Difficulty.Normal, notes.ToList());
        static SensorFrame Frame(double time, Vec3? acceleration = null, Vec3? gyroscope = null, Vec3? gravity = null)
        {
            return new SensorFrame(PlayerSlot.One, (long)(time * 100), time, acceleration ?? new Vec3(), gyroscope ?? new Vec3(), gravity ?? new Vec3(0, 9.81, 0));
        }

        static MotionRecognizer Calibrated(Vec3? gravity = null)
        {
            var motion = new MotionRecognizer();
            for (int i = 0; i < 80; i++) motion.Feed(Frame(i * .02, gravity: gravity));
            Check(motion.Calibrated, "Stationary calibration failed");
            return motion;
        }

        static void VerifyHabitRecognition()
        {
            var trainer = new MotionRecognizer.HabitTraining();
            double time = 1;
            SettleHabit(trainer, ref time, 85);
            var strokes = new[] { new Vec3(5, -5, 0), new Vec3(5, 5, 0), new Vec3(-5, -5, 0), new Vec3(-5, 5, 0) };
            for (int i = 0; i < strokes.Length; i++)
            {
                Check(trainer.Step == MotionRecognizer.HabitStep.Move && trainer.Direction == (Gesture)i, "prompt order and stillness");
                RecordHabit(trainer, ref time, strokes[i]);
                Check(trainer.AcceptedInDirection == 1 && trainer.Profile == null, "first repetition not a profile");
                RecordHabit(trainer, ref time, strokes[i] / 1.08);
            }
            Check(trainer.Step == MotionRecognizer.HabitStep.Ready && trainer.Progress == 1 && trainer.Profile != null, "complete validated profile");

            for (int i = 0; i < strokes.Length; i++)
            {
                Check(Calibrated().Feed(Frame(2, strokes[i])) == null, "default axis rules still reject 45 degree diagonal");
                var personalized = new MotionRecognizer();
                personalized.SetHabitProfile(trainer.Profile);
                // Recalibration changes orientation only, not this device's learned baseline-relative directions.
                Vec3 hold = new Vec3(4.905, 8.49571, 0);
                for (int sample = 0; sample < 80; sample++) personalized.Feed(Frame(sample * .02, gravity: hold));
                double upX = .5, upY = Math.Sqrt(.75);
                Vec3 stroke = strokes[i];
                Vec3 rolledStroke = new Vec3(stroke.X * upY + stroke.Y * upX, -stroke.X * upX + stroke.Y * upY, 0);
                Check(personalized.Feed(Frame(2, rolledStroke, gravity: hold))?.Gesture == (Gesture)i, "personal diagonal with rolled hold");
                Check(personalized.Feed(Frame(2.02, rolledStroke / -1, gravity: hold)) == null, "opposite rebound suppressed");
            }

            MotionRecognizer motion = Calibrated();
            motion.SetHabitProfile(trainer.Profile);
            motion.BeginCalibration();
            for (int sample = 0; sample < 80; sample++) motion.Feed(Frame(sample * .02));
            Check(motion.Feed(Frame(2, new Vec3(9, 0, 0))) == null, "midpoint of learned centers is ambiguous");
            Check(motion.Feed(Frame(2.03, strokes[1])) == null, "even an ambiguous onset suppresses return");
            Check(motion.Feed(Frame(2.5)) == null && motion.Feed(Frame(2.6, strokes[1])) == null, "no rearm across a gap");
            for (int sample = 0; sample < 10; sample++) motion.Feed(Frame(2.62 + sample * .02));
            Check(motion.Feed(Frame(2.83, strokes[1]))?.Gesture == Gesture.SwipeRight, "rearm after real quiet");
        }

        static void VerifyHabitRejection()
        {
            var trainer = new MotionRecognizer.HabitTraining();
            double time = 1;
            SettleHabit(trainer, ref time, 40);
            time += .15;
            SettleHabit(trainer, ref time, 40);
            Check(trainer.Step == MotionRecognizer.HabitStep.Baseline, "baseline requires contiguous quiet frames");
            SettleHabit(trainer, ref time, 40);
            RecordHabit(trainer, ref time, new Vec3(0, -3.5, 0));
            Check(trainer.Issue == MotionRecognizer.HabitIssue.Weak && trainer.AcceptedInDirection == 0, "weak sample");
            RecordHabit(trainer, ref time, new Vec3(2, -5, 0), new Vec3(0, 0, 3));
            Check(trainer.Issue == MotionRecognizer.HabitIssue.RotationOrDepth && trainer.AcceptedInDirection == 0, "rotational sample");
            RecordHabit(trainer, ref time, new Vec3(0, 0, 8));
            Check(trainer.Issue == MotionRecognizer.HabitIssue.RotationOrDepth && trainer.AcceptedInDirection == 0, "depth sample");
            RecordHabit(trainer, ref time, new Vec3(0, 7, 0));
            Check(trainer.Issue == MotionRecognizer.HabitIssue.WrongDirection && trainer.AcceptedInDirection == 0, "opposite sample");
            trainer.Feed(Frame(time += .02, new Vec3(5, -5, 0)));
            time += .15;
            SettleHabit(trainer, ref time, 14);
            Check(trainer.Issue == MotionRecognizer.HabitIssue.Interrupted && trainer.AcceptedInDirection == 0, "fragmented stroke");
            RecordHabit(trainer, ref time, new Vec3(5, -5, 0));
            RecordHabit(trainer, ref time, new Vec3(0, -8, 0));
            Check(trainer.Issue == MotionRecognizer.HabitIssue.Unsteady && trainer.AcceptedInDirection == 1, "inconsistent repetition leaves first sample");
            RecordHabit(trainer, ref time, new Vec3(5, -5, 0));
            RecordHabit(trainer, ref time, new Vec3(5, -5, 0));
            RecordHabit(trainer, ref time, new Vec3(5, -5, 0));
            Check(trainer.Step == MotionRecognizer.HabitStep.Retry && trainer.Issue == MotionRecognizer.HabitIssue.SimilarDirections &&
                trainer.Profile == null, "similar learned centers block entire profile");
        }

        static void SettleHabit(MotionRecognizer.HabitTraining trainer, ref double time, int frames)
        {
            for (int i = 0; i < frames; i++) trainer.Feed(Frame(time += .02));
        }

        static void RecordHabit(MotionRecognizer.HabitTraining trainer, ref double time, Vec3 stroke, Vec3? rotation = null)
        {
            for (int i = 0; i < 4; i++) trainer.Feed(Frame(time += .02, stroke, rotation));
            for (int i = 0; i < 3; i++) trainer.Feed(Frame(time += .02, stroke / -.7));
            SettleHabit(trainer, ref time, 15);
        }

        static void VerifyModelBeatValidation()
        {
            Check(ModelBeatChart.Validate(ModelFixture(), 12.025), "nearby decoded clip duration");
            Check(!ModelBeatChart.Validate(null, 12), "missing result");
            Check(!ModelBeatChart.Validate(ModelFixture(), 12.11) && !ModelBeatChart.Validate(ModelFixture(), double.NaN), "clip duration mismatch");
            var bad = ModelFixture(); bad.schema = 2;
            Check(!ModelBeatChart.Validate(bad, 12), "unexpected schema");
            bad = ModelFixture(); bad.duration = double.PositiveInfinity;
            Check(!ModelBeatChart.Validate(bad, 12), "nonfinite model duration");
            foreach (double time in new[] { double.NaN, double.NegativeInfinity, -.01, 12d, 13d })
            {
                bad = ModelFixture();
                bad.beats[time >= 12 ? bad.beats.Length - 1 : 0] = time;
                Check(!ModelBeatChart.Validate(bad, 12), "invalid beat time: " + time);
            }
            bad = ModelFixture(); bad.beats[1] = bad.beats[0];
            Check(!ModelBeatChart.Validate(bad, 12), "duplicate beat");
            bad = ModelFixture(); (bad.beats[1], bad.beats[2]) = (bad.beats[2], bad.beats[1]);
            Check(!ModelBeatChart.Validate(bad, 12), "unordered beats");
            bad = ModelFixture(); bad.beats = null;
            Check(!ModelBeatChart.Validate(bad, 12), "missing beats");
            bad = ModelFixture(); bad.downbeats = Array.Empty<double>();
            Check(ModelBeatChart.Validate(bad, 12), "beats are usable without a detected downbeat");
            foreach (double[] downbeats in new[] { null, new[] { .501 }, new[] { double.PositiveInfinity }, new[] { .5, .5 }, new[] { 2.5, .5 } })
            {
                bad = ModelFixture(); bad.downbeats = downbeats;
                Check(!ModelBeatChart.Validate(bad, 12), "downbeats must be an ordered subset");
            }
            Reject(() => ModelBeatChart.Build(bad, "bad", Difficulty.Normal));
            Reject(() => ModelBeatChart.Build(ModelFixture(), "bad", (Difficulty)3));
        }

        static void VerifyModelBeatDistribution()
        {
            Check(!ModelBeatChart.Validate(ModelFixture(12, new[] { .5, 1, 11.5 }), 12), "beats only in the safety margins");
            Check(!ModelBeatChart.Validate(ModelFixture(40, new[] { 3d, 7, 14, 21, 28, 35 }), 40), "too few beats across the song");
            Check(!ModelBeatChart.Validate(ModelFixture(50, Enumerable.Range(0, 80).Select(i => 5 + i * .2).ToArray()), 50), "many beats clustered in one part");
            double[] hole = Enumerable.Range(0, 10).Select(i => 2 + i * .5).Concat(Enumerable.Range(0, 30).Select(i => 17 + i * .5)).ToArray();
            Check(!ModelBeatChart.Validate(ModelFixture(34, hole), 34), "long interior gap despite good edges and count");
            Check(!ModelBeatChart.Validate(ModelFixture(12, Enumerable.Range(0, 580).Select(i => i * .02).ToArray()), 12), "frame-rate double triggers");

            var shortTrack = ModelFixture(4, new[] { 1d, 2.1, 3.1 });
            Check(ModelBeatChart.Validate(shortTrack, 4), "two usable model beats");
            Reject(() => ModelBeatChart.Build(shortTrack, "short", Difficulty.Easy)); // Neither two-beat phase is playable.
            Check(ModelBeatChart.Build(shortTrack, "short", Difficulty.Normal).Notes.Count == 2, "normal can use both beats");
        }

        static void VerifyModelBeatCharts()
        {
            var track = ModelFixture();
            Chart easy = ModelBeatChart.Build(track, "fixture", Difficulty.Easy);
            Chart normal = ModelBeatChart.Build(track, "fixture", Difficulty.Normal);
            Chart hard = ModelBeatChart.Build(track, "fixture", Difficulty.Hard);
            double[] playable = track.beats.Where(t => t >= 2 && t < track.duration - .65).ToArray();
            Check(easy.Notes.Select(n => n.Time).SequenceEqual(playable.Where(t => (t * 2) % 2 == 1)), "easy alternates beats aligned to the downbeat");
            Check(track.downbeats.Where(playable.Contains).All(t => easy.Notes.Any(n => n.Time == t)), "easy retains the first beats of each bar");
            Check(normal.Notes.Select(n => n.Time).SequenceEqual(playable), "normal retains all safely spaced beats");
            Check(hard.Notes.SequenceEqual(normal.Notes), "hard does not invent offbeats if all actual beats already fit");
            Check(normal.Notes.Take(5).Select(n => n.Gesture).SequenceEqual(new[]
                { Gesture.SwipeDown, Gesture.SwipeRight, Gesture.SwipeDown, Gesture.SwipeLeft, Gesture.SwipeUp }), "legacy directions");
            Check(normal.Title == "fixture" && normal.Difficulty == Difficulty.Normal && normal.Method == ModelBeatChart.Method &&
                normal.Duration == 12 && normal.Bpm == 120 && normal.Confidence == 0, "chart metadata without a model confidence claim");
            var judge = new Judge(hard);
            foreach (Note note in hard.Notes)
                Check(judge.Hit(note.Gesture, note.Time)?.Grade == Grade.Perfect, "exact imported beat hits its chart note");
            Check(judge.Score == hard.Notes.Count * 1000 && judge.Resolved == hard.Notes.Count, "score follows chart notes");
        }

        static void VerifyModelBeatSelection()
        {
            double[] beats = Enumerable.Range(0, 29).Select(i => .32 * i).ToArray();
            beats[7] = 2.27; // One irregular, retained timestamp — the BPM is still the .32 median.
            // 9.02 is playable by model duration (cutoff 9.04) but not by clip duration (8.95).
            beats[beats.Length - 1] = 9.02;
            var track = ModelFixture(9.69, beats, new[] { beats[7], beats[11], beats[15] });
            const double clipDuration = 9.60;
            Chart easy = ModelBeatChart.Build(track, "fast", Difficulty.Easy, clipDuration);
            Chart normal = ModelBeatChart.Build(track, "fast", Difficulty.Normal, clipDuration);
            Chart hard = ModelBeatChart.Build(track, "fast", Difficulty.Hard, clipDuration);
            Check(easy.Notes.Count < normal.Notes.Count && normal.Notes.Count < hard.Notes.Count, "different spacing retains different real beats");
            Check(normal.Notes[0].Time == beats[7] && hard.Notes[0].Time == beats[7], "competing spacing favors a downbeat");
            foreach (Chart chart in new[] { easy, normal, hard })
            {
                double gap = chart.Difficulty == Difficulty.Easy ? .70 : chart.Difficulty == Difficulty.Normal ? .40 : .30;
                Check(chart.Duration == clipDuration && chart.Bpm == 187.5, "actual clip duration and median BPM");
                for (int i = 0; i < chart.Notes.Count; i++)
                {
                    double time = chart.Notes[i].Time;
                    Check(time >= 2 && time < clipDuration - .65 && beats.Contains(time), "only original beats inside both margins");
                    if (i > 0) Check(time - chart.Notes[i - 1].Time >= gap - 1e-9, "difficulty spacing");
                }
            }
            Check(ModelBeatChart.Build(track, "fast", Difficulty.Hard).Notes.Any(n => n.Time == 9.02), "using the actual clock trims the real tail");
        }

        static ModelBeatTrack ModelFixture(double duration = 12, double[] beats = null, double[] downbeats = null)
        {
            return new ModelBeatTrack
            {
                schema = 1, duration = duration, beats = beats ?? Enumerable.Range(0, 24).Select(i => i * .5).ToArray(),
                downbeats = downbeats ?? (beats == null ? new[] { .5, 2.5, 4.5, 6.5, 8.5, 10.5 } : Array.Empty<double>())
            };
        }

        static float[] Clicks(double bpm, int seconds = 24)
        {
            const int rate = 11025; float[] pcm = new float[rate * seconds]; double beat = 60 / bpm;
            for (double time = .35; time < seconds - .2; time += beat)
                for (int i = 0; i < 800; i++)
                {
                    int p = (int)(time * rate) + i;
                    if (p < pcm.Length) pcm[p] += (float)(Math.Sin(2 * Math.PI * 100 * i / rate) * Math.Exp(-i / 150.0) * .8);
                }
            return pcm;
        }

        [Serializable]
        internal sealed class Packet
        {
            public int v = 1, player = 1;
            public string type = "", pin = "", deviceId = "test", name = "simulator", session = "";
            public long seq;
            public double t, sent;
            public double[] a = { 0, 0, 0 }, g = { 0, 0, 0 }, gravity = { 0, 9.81, 0 };
        }

        internal static async Task Send(UdpClient client, Packet packet)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(JsonUtility.ToJson(packet));
            await client.SendAsync(bytes, bytes.Length).ConfigureAwait(false);
        }

        internal static async Task<Dictionary<string, object>> Receive(UdpClient client)
        {
            Task<UdpReceiveResult> pending = client.ReceiveAsync();
            if (await Task.WhenAny(pending, Task.Delay(2500)).ConfigureAwait(false) != pending) throw new TimeoutException("UDP reply timeout");
            UdpReceiveResult packet = await pending.ConfigureAwait(false);
            return StrictJson.Object(Encoding.UTF8.GetString(packet.Buffer), 2048);
        }

        internal static async Task<Dictionary<string, object>> Pair(UdpClient client, SensorServer server, int slot, string device)
        {
            client.Connect(IPAddress.Loopback, server.Port);
            await Send(client, new Packet { type = "hello", player = slot, pin = server.Pin, deviceId = device, name = device }).ConfigureAwait(false);
            return await Receive(client).ConfigureAwait(false);
        }

        static async Task Network()
        {
            using (var server = new SensorServer(0))
            using (var first = new UdpClient())
            using (var second = new UdpClient())
            using (var other = new UdpClient())
            {
                first.Connect(IPAddress.Loopback, server.Port);
                await Send(first, new Packet { type = "hello", pin = "000000" }).ConfigureAwait(false);
                Check(StrictJson.String(await Receive(first).ConfigureAwait(false), "code") == "BAD_PIN", "wrong PIN");
                Check(StrictJson.String(await Pair(first, server, 3, "First").ConfigureAwait(false), "code") == "UNSUPPORTED_PLAYER", "unsupported slot");
                var welcome = await Pair(first, server, 1, "First").ConfigureAwait(false);
                string firstToken = StrictJson.String(welcome, "session");
                Check(firstToken.Length == 32 && StrictJson.Integer(welcome, "maxPlayers") == 2, "first welcome");
                Check(StrictJson.String(await Pair(other, server, 2, "First").ConfigureAwait(false), "code") == "DEVICE_IN_USE", "unique device identity");
                var secondWelcome = await Pair(second, server, 2, "Second").ConfigureAwait(false);
                string secondToken = StrictJson.String(secondWelcome, "session");
                Check(secondToken != firstToken && StrictJson.Integer(secondWelcome, "player") == 2, "independent second token");
                double sent = SensorServer.Now;
                await Send(first, new Packet { type = "ping", session = firstToken, sent = sent }).ConfigureAwait(false);
                Check(Math.Abs(StrictJson.Real(await Receive(first).ConfigureAwait(false), "sent") - sent) < 1e-6, "clock echo");

                int playerOne = 0, playerTwo = 0;
                server.FrameReceived += frame =>
                {
                    if (frame.Player == PlayerSlot.One) Interlocked.Increment(ref playerOne);
                    else Interlocked.Increment(ref playerTwo);
                };
                await Send(first, new Packet { type = "sensor", session = firstToken, seq = 0, t = SensorServer.Now }).ConfigureAwait(false);
                await Send(first, new Packet { type = "sensor", session = firstToken, seq = 0, t = SensorServer.Now }).ConfigureAwait(false);
                await Send(first, new Packet { type = "sensor", session = firstToken, seq = 1, t = SensorServer.Now - 5 }).ConfigureAwait(false);
                await Send(first, new Packet { type = "sensor", session = firstToken, seq = 2, t = SensorServer.Now + 5 }).ConfigureAwait(false);
                await Send(first, new Packet { type = "sensor", session = secondToken, seq = 3, t = SensorServer.Now }).ConfigureAwait(false);
                await Send(first, new Packet { type = "sensor", session = firstToken, player = 2, seq = 3, t = SensorServer.Now }).ConfigureAwait(false);
                byte[] invalid = Encoding.UTF8.GetBytes("{bad");
                await first.SendAsync(invalid, invalid.Length).ConfigureAwait(false);
                await Send(first, new Packet { type = "sensor", session = firstToken, seq = 4, t = SensorServer.Now }).ConfigureAwait(false);
                await Send(second, new Packet { type = "sensor", player = 2, session = secondToken, seq = 0, t = SensorServer.Now }).ConfigureAwait(false);
                await WaitUntil(() => Volatile.Read(ref playerOne) == 2 && Volatile.Read(ref playerTwo) == 1).ConfigureAwait(false);
                Check(server.Snapshot().Missing == 3 && server.Snapshot().Rejected >= 5, "replay, time and player validation");

                server.Vibrate(PlayerSlot.Two, 52);
                var haptic = await Receive(second).ConfigureAwait(false);
                Check(StrictJson.String(haptic, "type") == "haptic" && StrictJson.Integer(haptic, "strength") == 52 &&
                    StrictJson.String(haptic, "session") == secondToken && first.Available == 0, "haptics addressed to second phone");

                Check(server.ReserveRound(new[] { PlayerSlot.One, PlayerSlot.Two }), "reserve both phones");
                int revision = server.Snapshot(PlayerSlot.Two).Revision;
                await Send(second, new Packet { type = "calibrate", session = secondToken }).ConfigureAwait(false);
                await WaitUntil(() => server.Snapshot(PlayerSlot.Two).Revision > revision).ConfigureAwait(false);
                await Send(second, new Packet { type = "bye", session = secondToken }).ConfigureAwait(false);
                await WaitUntil(() => !server.Snapshot(PlayerSlot.Two).Connected).ConfigureAwait(false);
                Check(server.Snapshot(PlayerSlot.One).Connected, "slot one survives slot two disconnect");
                Check(StrictJson.String(await Pair(other, server, 2, "Replacement").ConfigureAwait(false), "code") == "SLOT_BUSY", "only original device may rejoin");
                var rejoin = await Pair(other, server, 2, "Second").ConfigureAwait(false);
                Check(StrictJson.String(rejoin, "session") != secondToken && server.Snapshot(PlayerSlot.Two).Connected, "rejoin with fresh token");
            }
        }

        static async Task WaitUntil(Func<bool> condition)
        {
            double deadline = SensorServer.Now + 2.5;
            while (!condition())
            {
                if (SensorServer.Now >= deadline) throw new TimeoutException("UDP processing timeout");
                await Task.Delay(10).ConfigureAwait(false);
            }
        }
    }
}
