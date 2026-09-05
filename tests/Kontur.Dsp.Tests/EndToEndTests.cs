using System;
using Kontur.Dsp;
using Xunit;

namespace Kontur.Dsp.Tests;

public class EndToEndTests
{
    private const double Fs = 48000.0;

    /// <summary>Feed a sine through the whole engine and confirm the level change matches the
    /// composite response. This is the claim the product makes, measured end to end.</summary>
    [Theory]
    [InlineData(100.0)]
    [InlineData(1000.0)]
    [InlineData(4000.0)]
    [InlineData(9000.0)]
    public void ProcessedAudio_MatchesTheAdvertisedCurve(double probeHz)
    {
        var e = new EqEngine { SampleRate = Fs, BandCount = 4 };
        e.SetBand(0, BandParameters.Default() with
        { Type = FilterType.LowShelf, FrequencyHz = 120.0, GainDb = 4.0, Q = 0.707 });
        e.SetBand(1, BandParameters.Default() with
        { FrequencyHz = 1000.0, GainDb = -5.0, Q = 2.0 });
        e.SetBand(2, BandParameters.Default() with
        { FrequencyHz = 4000.0, GainDb = 3.0, Q = 3.0 });
        e.SetBand(3, BandParameters.Default() with
        { Type = FilterType.HighShelf, FrequencyHz = 9000.0, GainDb = -3.0, Q = 0.707 });

        const int window = 65536;
        int bin = (int)Math.Round(probeHz * window / Fs);
        double exact = bin * Fs / window;
        double tau = 2.0 * Math.PI * bin / window;

        const int settle = 200000;
        var l = new double[settle];
        var r = new double[settle];
        for (int i = 0; i < settle; i++)
        {
            l[i] = Math.Sin(tau * i);
            r[i] = l[i];
        }
        e.ProcessBlock(l, r);

        var l2 = new double[window];
        var r2 = new double[window];
        for (int i = 0; i < window; i++)
        {
            l2[i] = Math.Sin(tau * (settle + i));
            r2[i] = l2[i];
        }
        e.ProcessBlock(l2, r2);

        double re = 0.0, im = 0.0;
        for (int i = 0; i < window; i++)
        {
            re += l2[i] * Math.Cos(tau * i);
            im += l2[i] * Math.Sin(tau * i);
        }
        double measuredDb = 20.0 * Math.Log10(2.0 * Math.Sqrt(re * re + im * im) / window);
        double expectedDb = e.MagnitudeDb(exact);

        Assert.True(Math.Abs(measuredDb - expectedDb) < 0.05,
            $"at {exact:F2} Hz: audio measured {measuredDb:F3} dB, curve advertised {expectedDb:F3} dB");
    }
}
