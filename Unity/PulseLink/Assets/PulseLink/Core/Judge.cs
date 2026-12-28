using System;
using System.Collections.Generic;

namespace PulseLink.Core
{
    public enum Grade { Perfect, Great, Good, Miss }
    [Serializable]
    public sealed class HitResult
    {
        public int Index;
        public Grade Grade;
        public double ErrorMs;
        public HitResult(int index, Grade grade, double errorMs) { Index = index; Grade = grade; ErrorMs = errorMs; }
    }
    public sealed class Judge
    {
        public const double HitWindow = .180;
        public Chart Chart { get; private set; }
        public HitResult[] Results { get; private set; }
        public int Score { get; private set; }
        public int Combo { get; private set; }
        public int MaxCombo { get; private set; }
        public int[] Counts { get; private set; } = new int[4];
        public int Resolved { get; private set; }
        public double Accuracy { get { return Resolved == 0 ? 100 : Score / (Resolved * 1000.0) * 100; } }
        public Judge(Chart chart) { chart.Validate(); Chart = chart; Results = new HitResult[chart.Notes.Count]; }
        public HitResult Hit(Gesture gesture, double songTime)
        {
            if (!Numeric.Finite(songTime)) return null;
            int index = -1; double best = HitWindow + 1e-8;
            for (int i = 0; i < Chart.Notes.Count; i++)
            {
                Note note = Chart.Notes[i];
                if (note.Time > songTime + HitWindow) break;
                if (Results[i] != null || note.Gesture != gesture) continue;
                double delta = Math.Abs(note.Time - songTime);
                if (delta <= best) { index = i; best = delta; }
            }
            if (index < 0) return null;
            Grade grade = best <= .060 + 1e-8 ? Grade.Perfect : best <= .110 + 1e-8 ? Grade.Great : Grade.Good;
            return Resolve(index, grade, (songTime - Chart.Notes[index].Time) * 1000);
        }
        public List<HitResult> Advance(double songTime)
        {
            var missed = new List<HitResult>();
            if (!Numeric.Finite(songTime)) return missed;
            for (int i = 0; i < Chart.Notes.Count && Chart.Notes[i].Time < songTime - HitWindow - 1e-8; i++)
                if (Results[i] == null) missed.Add(Resolve(i, Grade.Miss, 0));
            return missed;
        }
        HitResult Resolve(int index, Grade grade, double error)
        {
            var result = new HitResult(index, grade, error);
            Results[index] = result; Counts[(int)grade]++; Resolved++;
            Score += grade == Grade.Perfect ? 1000 : grade == Grade.Great ? 750 : grade == Grade.Good ? 400 : 0;
            Combo = grade == Grade.Miss ? 0 : Combo + 1; MaxCombo = Math.Max(MaxCombo, Combo); return result;
        }
    }
}
