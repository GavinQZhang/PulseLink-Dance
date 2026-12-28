using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using PulseLink.Core;
using UnityEngine;

namespace PulseLink.UnityRuntime
{
    /// <summary>Runs the bundled offline analyser out-of-process, never during a round.</summary>
    internal sealed class LocalBeatAnalysis
    {
        internal const string CacheName = "beat-this-small0-v1.json";
        const int MaxResultBytes = 320 * 1024, TimeoutMs = 120000;
        readonly string toolPath;
        internal int Starts { get; private set; }

        [Serializable]
        sealed class CachedTrack
        {
            public string variant, audioSha256;
            public ModelBeatTrack track;
        }

        internal LocalBeatAnalysis(string toolPath) => this.toolPath = toolPath;

        internal async Task<(ModelBeatTrack track, bool cached)> ReadAsync(SongEntry song, double duration, bool force, CancellationToken cancel)
        {
            string cache = Path.Combine(StoragePaths.SafeSongDirectory(song.id), CacheName);
            string digest = await Task.Run(() => HashAudio(song.audioPath), cancel);
            cancel.ThrowIfCancellationRequested();
            if (!force)
            {
                try
                {
                    if (File.Exists(cache))
                    {
                        var entry = JsonUtility.FromJson<CachedTrack>(ReadBounded(cache));
                        if (entry != null && entry.variant == ModelBeatChart.Method && entry.audioSha256 == digest &&
                            ModelBeatChart.Validate(entry.track, duration)) return (entry.track, true);
                    }
                }
                catch (Exception e) when (IsRecoverable(e))
                { UnityEngine.Debug.LogWarning("本地模型缓存不可读，将重新分析。" + e.GetType().Name); }
            }

            if (!File.Exists(toolPath)) throw new FileNotFoundException("缺少本地节拍分析组件。", toolPath);
            string temp = Path.Combine(StoragePaths.DataRoot, "Temp", "BeatAnalysis");
            Directory.CreateDirectory(temp);
            string output = Path.Combine(temp, Guid.NewGuid().ToString("N") + ".json");
            try
            {
                cancel.ThrowIfCancellationRequested();
                Starts++;
                string raw = await Task.Run(() => Run(song.audioPath, output, temp, cancel), cancel);
                cancel.ThrowIfCancellationRequested();
                var track = JsonUtility.FromJson<ModelBeatTrack>(raw);
                if (!ModelBeatChart.Validate(track, duration)) throw new InvalidDataException("模型输出未通过拍点、下拍或时长校验。");
                try
                {
                    AtomicFile.Write(cache, JsonUtility.ToJson(new CachedTrack
                    { variant = ModelBeatChart.Method, audioSha256 = digest, track = track }));
                }
                catch (Exception e) when (IsRecoverable(e))
                { UnityEngine.Debug.LogWarning("本地模型完成分析，但无法写入拍点缓存。" + e.GetType().Name); }
                return (track, false);
            }
            finally
            {
                try { File.Delete(output); }
                catch (Exception e) when (IsRecoverable(e)) { UnityEngine.Debug.LogWarning("无法清理本地分析临时文件。" + e.GetType().Name); }
            }
        }

        string Run(string audio, string output, string temp, CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            var info = new ProcessStartInfo
            {
                FileName = toolPath, WorkingDirectory = Path.GetDirectoryName(toolPath),
                Arguments = UnitySongLibrary.Quote(audio) + " " + UnitySongLibrary.Quote(output),
                UseShellExecute = false, CreateNoWindow = true
            };
            info.EnvironmentVariables["TMP"] = temp;
            info.EnvironmentVariables["TEMP"] = temp;
            using (Process process = Process.Start(info))
            {
                if (process == null) throw new IOException("无法启动本地节拍分析组件。");
                using (cancel.Register(() => Kill(process)))
                {
                    if (!process.WaitForExit(TimeoutMs))
                    {
                        Kill(process);
                        process.WaitForExit(3000);
                        cancel.ThrowIfCancellationRequested();
                        throw new TimeoutException("本地模型分析超时。");
                    }
                    cancel.ThrowIfCancellationRequested();
                    if (process.ExitCode != 0) throw new InvalidDataException("本地模型未完成分析，退出码 " + process.ExitCode + "。");
                }
            }
            return ReadBounded(output);
        }

        static void Kill(Process process)
        {
            try { if (!process.HasExited) process.Kill(); }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
        }

        static string ReadBounded(string path)
        {
            using (var stream = File.OpenRead(path))
            {
                if (stream.Length <= 0 || stream.Length > MaxResultBytes) throw new InvalidDataException("拍点文件体积无效。");
                using (var reader = new StreamReader(stream)) return reader.ReadToEnd();
            }
        }

        static string HashAudio(string path)
        {
            using (var data = File.OpenRead(path))
            using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "").ToLowerInvariant();
        }

        internal static bool IsRecoverable(Exception e) => e is IOException || e is InvalidDataException || e is UnauthorizedAccessException ||
            e is ArgumentException || e is InvalidOperationException || e is TimeoutException || e is System.ComponentModel.Win32Exception;
    }
}
