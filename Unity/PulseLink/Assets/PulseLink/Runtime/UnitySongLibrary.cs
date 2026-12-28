using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace PulseLink.UnityRuntime
{
    [Serializable]
    public sealed class SongEntry
    {
        public string id;
        public string title;
        public string resourcePath;
        public string audioPath;
        public double duration;
        public bool BuiltIn { get { return !string.IsNullOrEmpty(resourcePath); } }
    }

    public sealed class UnitySongLibrary
    {
        readonly List<SongEntry> songs = new List<SongEntry>();
        public IReadOnlyList<SongEntry> Songs { get { return songs; } }
        public string FfmpegPath { get; private set; }
        public UnitySongLibrary()
        {
            FfmpegPath = Path.Combine(Application.streamingAssetsPath, "Tools", "ffmpeg.exe");
            TextAsset builtinMetadata = Resources.Load<TextAsset>("BuiltInSongs");
            if (builtinMetadata == null) throw new FileNotFoundException("缺少内置曲目清单。");
            SongEntryList builtin = JsonUtility.FromJson<SongEntryList>(builtinMetadata.text);
            foreach (SongEntry item in builtin.songs)
            {
                AudioClip clip = Resources.Load<AudioClip>(item.resourcePath);
                if (clip == null) throw new FileNotFoundException("内置音乐缺失：" + item.title);
                item.duration = clip.length; songs.Add(item);
            }
            foreach (string metadata in Directory.EnumerateFiles(StoragePaths.Library, "song.json", SearchOption.AllDirectories))
            {
                try
                {
                    var song = JsonUtility.FromJson<SongEntry>(File.ReadAllText(metadata));
                    string audio = Path.Combine(Path.GetDirectoryName(metadata), "audio.wav");
                    if (song == null || string.IsNullOrWhiteSpace(song.title) || !File.Exists(audio)) continue;
                    song.id = new DirectoryInfo(Path.GetDirectoryName(metadata)).Name;
                    if (songs.Any(s => s.id == song.id)) continue;
                    StoragePaths.SafeSongDirectory(song.id); song.audioPath = audio; song.resourcePath = null; songs.Add(song);
                }
                catch (Exception ex) when (ex is IOException || ex is ArgumentException || ex is UnauthorizedAccessException)
                { UnityEngine.Debug.LogWarning("跳过无效曲目：" + ex.Message); }
            }
        }

        public async Task<SongEntry> ImportAsync(string path, CancellationToken token)
        {
            path = Path.GetFullPath(path);
            string hash = await Task.Run(() =>
            {
                using (var stream = File.OpenRead(path))
                using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant().Substring(0, 24);
            }, token);
            SongEntry existing = songs.FirstOrDefault(s => s.id == hash);
            if (existing != null) return existing;
            string directory = StoragePaths.SafeSongDirectory(hash); Directory.CreateDirectory(directory);
            string temporary = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".wav");
            try
            {
                await DecodeAsync(path, temporary, token);
                PcmAudio pcm = await Task.Run(() => WavePcm.Read(temporary), token);
                string audio = Path.Combine(directory, "audio.wav");
                if (File.Exists(audio)) File.Delete(audio);
                File.Move(temporary, audio);
                var song = new SongEntry { id = hash, title = Path.GetFileNameWithoutExtension(path), audioPath = audio, duration = pcm.Duration };
                AtomicFile.Write(Path.Combine(directory, "song.json"), JsonUtility.ToJson(song, true)); songs.Add(song);
                return song;
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }

        public void RemoveImported(SongEntry song)
        {
            if (song == null || song.BuiltIn || !songs.Contains(song)) throw new InvalidOperationException("仅可移除已导入的曲目。");
            string source = Path.GetDirectoryName(Path.GetFullPath(song.audioPath));
            string libraryRoot = StoragePaths.Library.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!source.StartsWith(libraryRoot, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("曲目目录无效。");
            string archive = Path.Combine(StoragePaths.DataRoot, "RemovedSongs");
            Directory.CreateDirectory(archive);
            Directory.Move(source, Path.Combine(archive, song.id + "-" + Guid.NewGuid().ToString("N")));
            songs.Remove(song);
        }

        public async Task DecodeAsync(string source, string destination, CancellationToken token)
        {
            if (!File.Exists(FfmpegPath)) throw new FileNotFoundException("缺少 FFmpeg，请使用完整的 Unity Windows 构建。", FfmpegPath);
            string[] args = { "-nostdin", "-v", "error", "-y", "-protocol_whitelist", "file,pipe,crypto,data", "-i", Path.GetFullPath(source), "-map", "0:a:0", "-vn", "-t", "901", "-ac", "2", "-ar", "44100", "-c:a", "pcm_s16le", destination };
            var info = new ProcessStartInfo(FfmpegPath) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, Arguments = string.Join(" ", args.Select(Quote)) };
            // Both decoding and its temporary output stay under the D-drive data directory.
            info.EnvironmentVariables["TEMP"] = Path.Combine(StoragePaths.DataRoot, "Temp");
            info.EnvironmentVariables["TMP"] = info.EnvironmentVariables["TEMP"]; Directory.CreateDirectory(info.EnvironmentVariables["TEMP"]);
            using (var process = Process.Start(info))
            {
                if (process == null) throw new IOException("无法启动音频解码器。");
                Task<string> errors = process.StandardError.ReadToEndAsync();
                using (token.Register(() => { try { if (!process.HasExited) process.Kill(); } catch (InvalidOperationException) { } }))
                {
                    bool exited = await Task.Run(() => process.WaitForExit(180000), token);
                    if (!exited) { process.Kill(); process.WaitForExit(); throw new IOException("音乐解码超过三分钟，请缩短文件后重试。"); }
                    string error = await errors; token.ThrowIfCancellationRequested();
                    if (process.ExitCode != 0) throw new InvalidDataException("音乐无法解码：" + (error.Length > 250 ? error.Substring(0, 250) : error));
                }
            }
        }

        public static string Quote(string argument)
        {
            var result = new StringBuilder("\""); int slashes = 0;
            foreach (char value in argument)
            {
                if (value == '\\') { slashes++; continue; }
                if (value == '"') { result.Append('\\', slashes * 2 + 1); result.Append('"'); }
                else { result.Append('\\', slashes); result.Append(value); }
                slashes = 0;
            }
            result.Append('\\', slashes * 2); result.Append('"'); return result.ToString();
        }

        public async Task<LoadedSong> LoadAsync(SongEntry song, CancellationToken token)
        {
            if (song.BuiltIn)
            {
                AudioClip clip = Resources.Load<AudioClip>(song.resourcePath);
                if (clip == null) throw new InvalidDataException("内置音乐无法加载。");
                float[] data = new float[clip.samples * clip.channels];
                if (!clip.GetData(data, 0)) throw new InvalidDataException("无法读取内置音乐采样，请使用解压到内存的音频导入设置。");
                var pcm = new PcmAudio { Channels = clip.channels, SampleRate = clip.frequency, Samples = data };
                float[] analysis = await Task.Run(pcm.AnalysisSamples, token);
                return new LoadedSong { Clip = clip, Analysis = analysis, Duration = pcm.Duration, OwnsClip = false };
            }
            PcmAudio imported = await Task.Run(() => WavePcm.Read(song.audioPath), token);
            float[] mono = await Task.Run(imported.AnalysisSamples, token);
            token.ThrowIfCancellationRequested();
            AudioClip created = AudioClip.Create(song.title, imported.Samples.Length / imported.Channels, imported.Channels, imported.SampleRate, false);
            if (!created.SetData(imported.Samples, 0)) { UnityEngine.Object.Destroy(created); throw new InvalidDataException("无法准备音频播放缓冲。"); }
            return new LoadedSong { Clip = created, Analysis = mono, Duration = imported.Duration, OwnsClip = true };
        }
    }

    public sealed class LoadedSong : IDisposable
    {
        public AudioClip Clip;
        public float[] Analysis;
        public double Duration;
        public bool OwnsClip;
        public void Dispose() { if (OwnsClip && Clip != null) UnityEngine.Object.Destroy(Clip); Clip = null; Analysis = null; }
    }
    [Serializable] public sealed class SongEntryList { public SongEntry[] songs; }
}
