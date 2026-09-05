using System;
using System.IO;

namespace Kontur.Offline;

public sealed class AudioBuffer
{
    public double[] Left = Array.Empty<double>();
    public double[] Right = Array.Empty<double>();
    public int SampleRate;
    public bool IsStereo;
}

public static class WavIo
{
    public static AudioBuffer Read(string path)
    {
        using var fs = File.OpenRead(path);
        using var br = new BinaryReader(fs);

        if (new string(br.ReadChars(4)) != "RIFF") throw new InvalidDataException("not a RIFF file");
        br.ReadInt32();
        if (new string(br.ReadChars(4)) != "WAVE") throw new InvalidDataException("not a WAVE file");

        int channels = 0, sampleRate = 0, bits = 0, format = 0;
        byte[] data = Array.Empty<byte>();

        while (fs.Position + 8 <= fs.Length)
        {
            string id = new string(br.ReadChars(4));
            int size = br.ReadInt32();
            long next = fs.Position + size + (size & 1);
            if (id == "fmt ")
            {
                format = br.ReadInt16();
                channels = br.ReadInt16();
                sampleRate = br.ReadInt32();
                br.ReadInt32();
                br.ReadInt16();
                bits = br.ReadInt16();
            }
            else if (id == "data")
            {
                data = br.ReadBytes(size);
            }
            if (next > fs.Length) break;
            fs.Position = next;
        }

        if (channels < 1 || channels > 2) throw new InvalidDataException($"unsupported channel count {channels}");
        bool isFloat = format == 3;
        if (!isFloat && format != 1) throw new InvalidDataException($"unsupported format tag {format}");
        if (!isFloat && bits != 16) throw new InvalidDataException($"unsupported PCM depth {bits}");
        if (isFloat && bits != 32) throw new InvalidDataException($"unsupported float depth {bits}");

        int bytesPerSample = bits / 8;
        int frames = data.Length / (bytesPerSample * channels);
        var buf = new AudioBuffer
        {
            SampleRate = sampleRate,
            IsStereo = channels == 2,
            Left = new double[frames],
            Right = new double[frames],
        };

        for (int i = 0; i < frames; i++)
        {
            for (int ch = 0; ch < channels; ch++)
            {
                int off = (i * channels + ch) * bytesPerSample;
                double v = isFloat
                    ? BitConverter.ToSingle(data, off)
                    : BitConverter.ToInt16(data, off) / 32768.0;
                if (ch == 0) buf.Left[i] = v; else buf.Right[i] = v;
            }
            if (channels == 1) buf.Right[i] = buf.Left[i];
        }
        return buf;
    }

    /// <summary>Writes 32-bit float so the round trip adds no quantisation of its own.</summary>
    public static void Write(string path, AudioBuffer buf)
    {
        int channels = buf.IsStereo ? 2 : 1;
        int frames = buf.Left.Length;
        int dataBytes = frames * channels * 4;

        using var fs = File.Create(path);
        using var bw = new BinaryWriter(fs);
        bw.Write("RIFF".ToCharArray());
        bw.Write(36 + dataBytes);
        bw.Write("WAVE".ToCharArray());
        bw.Write("fmt ".ToCharArray());
        bw.Write(16);
        bw.Write((short)3);
        bw.Write((short)channels);
        bw.Write(buf.SampleRate);
        bw.Write(buf.SampleRate * channels * 4);
        bw.Write((short)(channels * 4));
        bw.Write((short)32);
        bw.Write("data".ToCharArray());
        bw.Write(dataBytes);

        for (int i = 0; i < frames; i++)
        {
            bw.Write((float)buf.Left[i]);
            if (channels == 2) bw.Write((float)buf.Right[i]);
        }
    }
}
