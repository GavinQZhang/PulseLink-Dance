using System;
using System.Collections.Generic;
using System.IO;

namespace PulseLink.Core
{
    [Serializable]
    public sealed class ModelBeatTrack
    {
        public int schema;
        public double duration;
        public double[] beats, downbeats;
    }

    /// <summary>Validates local Beat This output and selects playable notes without changing their timestamps.</summary>
    public static class ModelBeatChart
    {
        public const string Method = "beat-this/small0-v1";
        const double LeadIn = 2, LeadOut = .65, DurationTolerance = .10;
        const double EasyGap = .70, NormalGap = .40, HardGap = .30;
        const double GapEpsilon = 1e-9; // Allow machine rounding at a minimum-gap boundary.
        static readonly Gesture[] Pattern =
        {
            Gesture.SwipeDown, Gesture.SwipeRight, Gesture.SwipeDown, Gesture.SwipeLeft,
            Gesture.SwipeUp, Gesture.SwipeDown, Gesture.SwipeLeft, Gesture.SwipeRight
        };

        public static bool Validate(ModelBeatTrack track, double expectedDuration)
        {
            return TryValidate(track, expectedDuration, out _, out _, out _, out _);
        }

        public static Chart Build(ModelBeatTrack track, string title, Difficulty difficulty)
        {
            return Build(track, title, difficulty, track?.duration ?? double.NaN);
        }

        /// <summary>Uses the actual clip duration for chart metadata and the playable end boundary.</summary>
        public static Chart Build(ModelBeatTrack track, string title, Difficulty difficulty, double expectedDuration)
        {
            if (!TryValidate(track, expectedDuration, out double period, out int first, out int end, out bool[] accents))
                throw new InvalidDataException("本地模型未返回有效或足够的节拍。");
            double minGap;
            switch (difficulty)
            {
                case Difficulty.Easy: minGap = EasyGap; break;
                case Difficulty.Normal: minGap = NormalGap; break;
                case Difficulty.Hard: minGap = HardGap; break;
                default: throw new ArgumentOutOfRangeException(nameof(difficulty));
            }

            List<int> selected;
            if (difficulty == Difficulty.Easy)
            {
                // Pick one of the two alternating beat phases. Prefer the phase with more retained
                // downbeats (e.g. the first beats of each 4/4 bar), not a phase restarted after trimming.
                int anchor = Array.IndexOf(accents, true);
                int parity = (anchor < 0 ? 0 : anchor) & 1;
                selected = Select(track.beats, accents, first, end, minGap, parity, out int downbeatCount);
                var alternate = Select(track.beats, accents, first, end, minGap, 1 - parity, out int alternateDownbeatCount);
                if (alternate.Count >= 2 && (selected.Count < 2 || alternateDownbeatCount > downbeatCount))
                    selected = alternate;
            }
            else
            {
                selected = Select(track.beats, accents, first, end, minGap, -1, out _);
            }
            if (selected.Count < 2) throw new InvalidDataException("本地模型节拍过少，无法生成当前难度的谱面。");

            var notes = new List<Note>(selected.Count);
            foreach (int index in selected)
                notes.Add(new Note(track.beats[index], Pattern[notes.Count % Pattern.Length]));
            // Chart v1 requires a numeric confidence field. Zero is an unavailable placeholder for
            // this Method, not a prediction or a percentage to show in the UI.
            var chart = new Chart(title, expectedDuration, Math.Round(60 / period, 2), 0, Method, difficulty, notes);
            chart.Validate();
            return chart;
        }

        static bool TryValidate(ModelBeatTrack track, double expectedDuration, out double period,
            out int first, out int end, out bool[] accents)
        {
            period = 0; first = end = 0; accents = null;
            if (track == null || track.schema != 1 || !ValidDuration(track.duration) || !ValidDuration(expectedDuration) ||
                Math.Abs(track.duration - expectedDuration) > DurationTolerance + GapEpsilon ||
                track.beats == null || track.beats.Length < 3 || track.beats.Length > 5000 ||
                track.downbeats == null || track.downbeats.Length > track.beats.Length)
                return false;

            double[] beats = track.beats;
            var intervals = new double[beats.Length - 1];
            int shortIntervals = 0;
            for (int i = 0; i < beats.Length; i++)
            {
                if (!Numeric.Finite(beats[i]) || beats[i] < 0 || beats[i] >= track.duration ||
                    beats[i] >= expectedDuration || (i > 0 && beats[i] <= beats[i - 1]))
                    return false;
                if (i == 0) continue;
                intervals[i - 1] = beats[i] - beats[i - 1];
                if (intervals[i - 1] < .14) shortIntervals++;
            }
            // Keep isolated close predictions so each difficulty can choose the better beat,
            // but reject tracks dominated by double triggers or outside Chart's supported tempo.
            if (shortIntervals * 5 > intervals.Length) return false;
            Array.Sort(intervals);
            int middle = intervals.Length / 2;
            period = intervals.Length % 2 == 0 ? (intervals[middle - 1] + intervals[middle]) / 2 : intervals[middle];
            if (period < .20 - GapEpsilon || period > 2 + GapEpsilon) return false;

            accents = new bool[beats.Length];
            int beatIndex = 0;
            double previous = -1;
            foreach (double downbeat in track.downbeats)
            {
                if (!Numeric.Finite(downbeat) || downbeat < 0 || downbeat <= previous) return false;
                while (beatIndex < beats.Length && beats[beatIndex] < downbeat) beatIndex++;
                // Beat This snaps each downbeat to its nearest emitted beat before serialization.
                if (beatIndex == beats.Length || beats[beatIndex] != downbeat) return false;
                accents[beatIndex] = true;
                previous = downbeat;
            }

            double playableEnd = expectedDuration - LeadOut;
            while (first < beats.Length && beats[first] < LeadIn) first++;
            end = beats.Length;
            while (end > first && beats[end - 1] >= playableEnd) end--;
            double playableLength = playableEnd - LeadIn;
            if (end - first < Math.Max(2, Math.Ceiling(playableLength / 3))) return false;

            // Allow quiet intros/outros and tempo changes, but not a small cluster standing in for
            // an entire song or several empty bars in the middle of the playable area.
            double edgeGap = Math.Min(playableLength * .4, Math.Max(6, 8 * period));
            if (beats[first] - LeadIn > edgeGap || playableEnd - beats[end - 1] > edgeGap ||
                beats[end - 1] - beats[first] < playableLength * .4) return false;
            double maxGap = Math.Max(6, 8 * period);
            for (int i = first + 1; i < end; i++)
                if (beats[i] - beats[i - 1] > maxGap) return false;
            return true;
        }

        static bool ValidDuration(double duration)
        {
            return Numeric.Finite(duration) && duration >= 4 && duration <= 901;
        }

        static List<int> Select(double[] beats, bool[] accents, int first, int end, double gap, int parity, out int downbeats)
        {
            var candidates = new List<int>(end - first);
            for (int i = first; i < end; i++)
                if (parity < 0 || (i & 1) == parity) candidates.Add(i);

            // Linear weighted interval scheduling: maximize playable note count, then keep as many
            // downbeats as possible among equally dense choices. Avoid dropping two safe notes
            // just to keep a single accent between them.
            int n = candidates.Count;
            // One extra note outweighs all possible downbeats combined.
            int noteWeight = n + 1;
            var best = new int[n + 1];
            var back = new int[n];
            var take = new bool[n];
            int compatible = 0;
            for (int i = 0; i < n; i++)
            {
                int index = candidates[i];
                while (compatible < i && beats[index] - beats[candidates[compatible]] + GapEpsilon >= gap) compatible++;
                int withNote = best[compatible] + noteWeight + (accents[index] ? 1 : 0);
                take[i] = withNote > best[i];
                best[i + 1] = take[i] ? withNote : best[i];
                back[i] = compatible;
            }

            downbeats = best[n] % noteWeight;
            var selected = new List<int>(best[n] / noteWeight);
            for (int i = n - 1; i >= 0;)
            {
                if (!take[i]) { i--; continue; }
                selected.Add(candidates[i]);
                i = back[i] - 1;
            }
            selected.Reverse();
            return selected;
        }
    }
}
