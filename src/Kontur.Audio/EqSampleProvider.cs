using System;
using Kontur.Dsp;
using NAudio.Wave;

namespace Kontur.Audio;

/// <summary>Runs the EQ engine inside the audio callback. De-interleaves to double, processes,
/// re-interleaves. Buffers grow only when a host asks for a bigger block than it ever has
/// before, so the steady state allocates nothing.</summary>
public sealed class EqSampleProvider : ISampleProvider
{
    readonly ISampleProvider _source;
    double[] _left = new double[4096];
    double[] _right = new double[4096];
    float _peakIn;
    float _peakOut;

    public EqSampleProvider(ISampleProvider source, EqEngine engine)
    {
        _source = source;
        Engine = engine;
        Engine.SampleRate = source.WaveFormat.SampleRate;
    }

    public EqEngine Engine { get; }

    public WaveFormat WaveFormat => _source.WaveFormat;

    /// <summary>Peak since the last read, for the meters. Reading clears it.</summary>
    public (float In, float Out) TakePeaks()
    {
        var p = (_peakIn, _peakOut);
        _peakIn = 0f;
        _peakOut = 0f;
        return p;
    }

    public int Read(Span<float> buffer)
    {
        int read = _source.Read(buffer);
        if (read <= 0) return read;

        int channels = WaveFormat.Channels;
        int frames = read / channels;
        if (_left.Length < frames)
        {
            _left = new double[frames];
            _right = new double[frames];
        }

        for (int i = 0; i < frames; i++)
        {
            float l = buffer[i * channels];
            float r = channels > 1 ? buffer[i * channels + 1] : l;
            float a = Math.Abs(l);
            float b = Math.Abs(r);
            if (a > _peakIn) _peakIn = a;
            if (b > _peakIn) _peakIn = b;
            _left[i] = l;
            _right[i] = r;
        }

        Engine.ProcessBlock(_left.AsSpan(0, frames), _right.AsSpan(0, frames));

        for (int i = 0; i < frames; i++)
        {
            float l = (float)_left[i];
            float r = (float)_right[i];
            float a = Math.Abs(l);
            float b = Math.Abs(r);
            if (a > _peakOut) _peakOut = a;
            if (b > _peakOut) _peakOut = b;
            buffer[i * channels] = l;
            if (channels > 1) buffer[i * channels + 1] = r;
            for (int c = 2; c < channels; c++) buffer[i * channels + c] = 0f;
        }
        return read;
    }
}
