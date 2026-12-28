using System;
using System.Threading;
using System.Threading.Tasks;
using PulseLink.Core;

namespace PulseLink.UnityRuntime
{
    internal sealed class BeatPreparation
    {
        readonly LocalBeatAnalysis model;
        internal BeatPreparation(LocalBeatAnalysis model) => this.model = model;

        internal async Task<(Chart chart, string source)> CreateAsync(SongEntry song, LoadedSong loaded, Difficulty difficulty,
            double? manual, bool preferModel, bool force, CancellationToken cancel)
        {
            bool modelAttempt = !song.BuiltIn && !manual.HasValue && preferModel;
            if (modelAttempt)
            {
                try
                {
                    var result = await model.ReadAsync(song, loaded.Duration, force, cancel);
                    cancel.ThrowIfCancellationRequested();
                    Chart next = ModelBeatChart.Build(result.track, song.title, difficulty, loaded.Duration);
                    string suffix = result.cached ? " · 已缓存" : "";
                    return (next, $"本地模型 · {result.track.downbeats.Length} 个小节首拍" + suffix);
                }
                catch (Exception e) when (LocalBeatAnalysis.IsRecoverable(e))
                {
                    cancel.ThrowIfCancellationRequested();
                    // A malformed or unavailable model should never block import of a chart the classic analyser can handle.
                    UnityEngine.Debug.LogWarning("本地模型分析不可用，继续使用传统分析。" + e.GetType().Name + "：" + e.Message);
                }
            }
            var classic = await Task.Run(() => BeatAnalyzer.Analyze(loaded.Analysis, 11025, song.title, difficulty, manual), cancel);
            cancel.ThrowIfCancellationRequested();
            string label = manual.HasValue ? "手动 BPM" : modelAttempt ? "传统分析 · 模型未采用" : song.BuiltIn ? "内置曲 · 传统分析" : "传统分析";
            return (classic, label);
        }
    }
}
