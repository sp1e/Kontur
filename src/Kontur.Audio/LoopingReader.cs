using System;
using NAudio.Wave;

namespace Kontur.Audio;

/// <summary>Reads a file as float samples and, when Loop is on, wraps to the start instead of
/// ending. Tuning an EQ means hearing the same eight bars forty times; a player that stops at
/// the end of the file makes you reach for the transport every time.</summary>
public sealed class LoopingReader : ISampleProvider, IDisposable
{
    readonly AudioFileReader _file;

    public LoopingReader(string path)
    {
        _file = new AudioFileReader(path);
    }

    public bool Loop { get; set; } = true;

    public WaveFormat WaveFormat => _file.WaveFormat;

    public double PositionSeconds => _file.CurrentTime.TotalSeconds;

    public double DurationSeconds => _file.TotalTime.TotalSeconds;

    public int Read(Span<float> buffer)
    {
        int total = 0;
        bool wrapped = false;
        while (total < buffer.Length)
        {
            int n = _file.Read(buffer.Slice(total));
            if (n > 0)
            {
                total += n;
                wrapped = false;
                continue;
            }
            // A second empty read straight after rewinding means the file yields nothing.
            if (!Loop || wrapped) break;
            _file.Position = 0;
            wrapped = true;
        }
        return total;
    }

    public void Dispose() => _file.Dispose();
}
