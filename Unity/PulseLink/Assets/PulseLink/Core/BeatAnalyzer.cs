using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;

namespace PulseLink.Core
{

/// <summary>Local, deterministic onset-strength / tempo / phase analysis. No upload or online model.</summary>
public static class BeatAnalyzer
{
    public static Chart Analyze(float[] mono, int sampleRate, string title, Difficulty difficulty, double? bpmOverride = null)
    {
        if (sampleRate < 8000 || mono.Length < sampleRate * 4) throw new InvalidDataException("音乐过短，至少需要 4 秒。");
        double duration = mono.Length / (double)sampleRate;
        if (duration > 900.05) throw new InvalidDataException("单曲上限为 15 分钟，请先裁剪音乐。");
        const int window = 512;
        int hop = Math.Max(1, sampleRate / 50), count = (mono.Length - window) / hop;
        var envelope = new double[count]; var energy = new double[count];
        var fft = new Complex[window]; var previous = new double[window / 2];
        for (int frame = 0; frame < count; frame++)
        {
            double rms = 0;
            for (int j = 0; j < window; j++)
            {
                double x = mono[frame * hop + j];
                if (!Numeric.Finite(x)) x = 0;
                rms += x * x; fft[j] = x * (.5 - .5 * Math.Cos(2 * Math.PI * j / (window - 1)));
            }
            Fft(fft); double flux = 0;
            for (int k = 1; k < previous.Length; k++)
            {
                double magnitude = Math.Log(1 + fft[k].Magnitude);
                flux += Math.Max(0, magnitude - previous[k]) * (k < 12 ? 2 : 1);
                previous[k] = magnitude;
            }
            envelope[frame] = flux; energy[frame] = Math.Sqrt(rms / window);
        }
        if (energy.Max() < .002) throw new InvalidDataException("文件近乎静音，无法生成有效谱面。");
        var strength = new double[count];
        for (int i = 0; i < count; i++)
        {
            double local = 0; int a = Math.Max(0, i - 12), b = Math.Min(count - 1, i + 12);
            for (int j = a; j <= b; j++) local += envelope[j];
            strength[i] = Math.Max(0, envelope[i] - local / (b - a + 1) * .8);
        }
        double dt = hop / (double)sampleRate, power = strength.Sum(x => x * x);
        double bestScore = -1, bpm = 120;
        // Half/double-time ambiguity is unavoidable. Mild preference for the playable range.
        for (double candidate = 65; candidate <= 180; candidate += .25)
        {
            double lag = 60 / candidate / dt, score = 0, normalizer = 0;
            for (int i = (int)Math.Ceiling(lag); i < count; i++)
            {
                double old = Interpolate(strength, i - lag);
                score += strength[i] * old; normalizer += strength[i] * strength[i];
            }
            score /= Math.Max(1e-9, normalizer);
            score *= candidate is >= 90 and <= 150 ? 1.04 : 1;
            if (score > bestScore) { bestScore = score; bpm = candidate; }
        }
        if (bpmOverride is { } manual)
        {
            if (!Numeric.Finite(manual) || manual is < 40 or > 240) throw new ArgumentOutOfRangeException(nameof(bpmOverride));
            bpm = manual;
        }
        // Refine tempo against the whole track. Autocorrelation alone quantizes the lag
        // to analysis frames (e.g. 90 BPM can become 91 BPM and drift over a song).
        double bestPhase = 0, phaseScore = -1, refinedBpm = bpm;
        double from = bpmOverride.HasValue ? bpm : Math.Max(40, bpm - Math.Max(2, bpm * .035));
        double to = bpmOverride.HasValue ? bpm : Math.Min(240, bpm + Math.Max(2, bpm * .035));
        for (double candidate = from; candidate <= to + .001; candidate += .05)
        {
            double candidatePeriod = 60 / candidate;
            for (double phase = 0; phase < candidatePeriod; phase += dt / 2)
            {
                double score = 0; int steps = 0;
                for (double time = phase; time < duration - .1; time += candidatePeriod)
                { score += Interpolate(strength, (time - window / (2.0 * sampleRate)) / dt); steps++; }
                score /= Math.Max(1, steps);
                if (score > phaseScore) { phaseScore = score; bestPhase = phase; refinedBpm = candidate; }
            }
        }
        bpm = refinedBpm; double period = 60 / bpm;
        // Center of FFT window adds latency: refine each grid point against nearby onsets.
        var notes = new List<Note>();
        int stride = difficulty == Difficulty.Easy ? 2 : 1;
        double minimumGap = difficulty == Difficulty.Easy ? .70 : difficulty == Difficulty.Normal ? .40 : .30;
        Gesture[] pattern = { Gesture.SwipeDown, Gesture.SwipeRight, Gesture.SwipeDown, Gesture.SwipeLeft, Gesture.SwipeUp, Gesture.SwipeDown, Gesture.SwipeLeft, Gesture.SwipeRight };
        int beat = 0; double peak = energy.Max(), meanStrength = strength.Average();
        for (double t = bestPhase; t < duration - .65; t += period, beat++)
        {
            if (t < 2 || beat % stride != 0) continue;
            double refined = Refine(t, strength, dt, window / (2.0 * sampleRate));
            int index = Numeric.Clamp((int)((refined - window / (2.0 * sampleRate)) / dt), 0, energy.Length - 1);
            if (energy[index] < Math.Max(.002, peak * .035)) continue;
            if (notes.Count != 0 && refined - notes[notes.Count - 1].Time < minimumGap) continue;
            notes.Add(new Note(Math.Round(refined, 4), pattern[notes.Count % pattern.Length]));
            if (difficulty == Difficulty.Hard && period > .65)
            {
                double off = Refine(t + period / 2, strength, dt, window / (2.0 * sampleRate));
                int oi = Numeric.Clamp((int)(off / dt), 0, count - 1);
                if (off < duration - .65 && off - refined >= minimumGap && strength[oi] > meanStrength * 1.6)
                    notes.Add(new Note(Math.Round(off, 4), pattern[notes.Count % pattern.Length]));
            }
        }
        if (notes.Count < 2) throw new InvalidDataException("有效音乐或节奏太少，请换一首音乐。");
        var confidence = power < 1e-8 ? 0 : Numeric.Clamp(bestScore, 0, 1);
        var chart = new Chart(title, duration, Math.Round(bpm, 2), confidence,
            bpmOverride.HasValue ? "spectral-flux/manual-tempo-v1" : "spectral-flux/autocorrelation-v1", difficulty, notes);
        chart.Validate(); return chart;
    }
    private static double Refine(double time, double[] s, double dt, double center)
    {
        int mid = (int)Math.Round((time - center) / dt), best = Numeric.Clamp(mid, 0, s.Length - 1);
        for (int j = Math.Max(0, mid - 2); j <= Math.Min(s.Length - 1, mid + 2); j++) if (s[j] > s[best]) best = j;
        return Math.Max(0, best * dt + center);
    }
    private static double Interpolate(double[] x, double index)
    {
        int i = (int)Math.Floor(index); if (i < 0 || i + 1 >= x.Length) return 0;
        return x[i] + (x[i + 1] - x[i]) * (index - i);
    }
    private static void Fft(Complex[] a)
    {
        int n = a.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1; for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit; if (i < j) (a[i], a[j]) = (a[j], a[i]);
        }
        for (int len = 2; len <= n; len <<= 1)
        {
            var root = Complex.FromPolarCoordinates(1, -2 * Math.PI / len);
            for (int i = 0; i < n; i += len)
            {
                Complex w = Complex.One;
                for (int j = 0; j < len / 2; j++)
                { var u = a[i + j]; var v = a[i + j + len / 2] * w; a[i + j] = u + v; a[i + j + len / 2] = u - v; w *= root; }
            }
        }
    }
}

}
