using System;
using System.IO;

namespace PulseLink.UnityRuntime
{
    public sealed class PcmAudio
    {
        public int Channels;
        public int SampleRate;
        public float[] Samples;
        public double Duration { get { return Samples.Length / (double)(Channels * SampleRate); } }

        public float[] AnalysisSamples()
        {
            int frames = Samples.Length / Channels;
            int length = (int)(frames * 11025L / SampleRate);
            float[] mono = new float[length];
            // Average each source interval; preserve the original four-sample box filter at 44.1 kHz.
            for (int i = 0; i < length; i++)
            {
                int first = (int)(i * (long)SampleRate / 11025);
                int last = Math.Min(frames, (int)((i + 1L) * SampleRate / 11025));
                double sum = 0; int count = 0;
                for (int frame = first; frame < Math.Max(first + 1, last) && frame < frames; frame++)
                    for (int channel = 0; channel < Channels; channel++) { sum += Samples[frame * Channels + channel]; count++; }
                mono[i] = count == 0 ? 0 : (float)(sum / count);
            }
            return mono;
        }
    }

    public static class WavePcm
    {
        public static PcmAudio Read(string path)
        {
            using (var stream = File.OpenRead(path))
            using (var reader = new BinaryReader(stream))
            {
                if (stream.Length < 44 || new string(reader.ReadChars(4)) != "RIFF") throw new InvalidDataException("不是有效的 WAV 文件。");
                reader.ReadUInt32();
                if (new string(reader.ReadChars(4)) != "WAVE") throw new InvalidDataException("缺少 WAV 标识。");
                ushort format = 0, channels = 0, bits = 0; int rate = 0; long dataOffset = -1; uint dataLength = 0;
                while (stream.Position + 8 <= stream.Length)
                {
                    string name = new string(reader.ReadChars(4)); uint size = reader.ReadUInt32(); long next = stream.Position + size;
                    if (next > stream.Length) throw new InvalidDataException("WAV 数据被截断。");
                    if (name == "fmt ")
                    {
                        if (size < 16) throw new InvalidDataException("WAV 格式块无效。");
                        format = reader.ReadUInt16(); channels = reader.ReadUInt16(); rate = reader.ReadInt32();
                        reader.ReadUInt32(); reader.ReadUInt16(); bits = reader.ReadUInt16();
                    }
                    else if (name == "data") { dataOffset = stream.Position; dataLength = size; }
                    stream.Position = Math.Min(stream.Length, next + (size & 1));
                }
                if (format != 1 || bits != 16 || channels < 1 || channels > 2 || rate < 8000 || rate > 192000 || dataOffset < 0)
                    throw new InvalidDataException("内部音频必须是 16 位单/双声道 PCM WAV，请重新导入。");
                if (dataLength % (channels * 2) != 0 || dataLength > rate * (long)channels * 2 * 901)
                    throw new InvalidDataException("WAV 长度无效或超过 15 分钟。");
                int count = checked((int)(dataLength / 2)); float[] samples = new float[count]; stream.Position = dataOffset;
                for (int i = 0; i < count; i++) samples[i] = reader.ReadInt16() / 32768f;
                var pcm = new PcmAudio { Channels = channels, SampleRate = rate, Samples = samples };
                if (pcm.Duration < 4 || pcm.Duration > 900.05) throw new InvalidDataException("支持 4 秒至 15 分钟的音乐。");
                return pcm;
            }
        }
    }
}
