using System;
using Kontur.Dsp;
using Xunit;

namespace Kontur.Dsp.Tests;

/// <summary>Proves the per-sample state update realises the analytic response the golden
/// vectors validated. Those test the formulas; this tests the code that runs them.</summary>
public class SectionConformanceTests
{
    private const int Window = 65536;
    private const double Fs = 48000.0;

    private static double MeasureDb(FilterType type, double f0, double gainDb, double q, int bin)
    {
        var c = SvfCoefficients.For(type, f0, gainDb, q, Fs);

        c.ToBiquad(out _, out _, out _, out _, out double a2);
        double radius = Math.Sqrt(Math.Abs(a2));
        int settle = 1024;
        if (radius > 0.0 && radius < 1.0)
        {
            double n = 16.1 / -Math.Log(radius);
            settle = n > 4000000 ? 4000000 : (int)Math.Ceiling(n);
            if (settle < 1024) settle = 1024;
        }

        var s = new SvfSection();
        s.Reset();
        double tau = 2.0 * Math.PI * bin / Window;
        for (int n2 = 0; n2 < settle; n2++) s.Process(in c, Math.Sin(tau * n2));

        double re = 0.0, im = 0.0;
        for (int n2 = 0; n2 < Window; n2++)
        {
            double y = s.Process(in c, Math.Sin(tau * (settle + n2)));
            re += y * Math.Cos(tau * n2);
            im += y * Math.Sin(tau * n2);
        }
        return 20.0 * Math.Log10(2.0 * Math.Sqrt(re * re + im * im) / Window);
    }

    [Theory]
    [InlineData(FilterType.Bell, 1000.0, -12.0, 4.0, 1000.0)]
    [InlineData(FilterType.Bell, 1000.0, 12.0, 0.707, 1000.0)]
    [InlineData(FilterType.Bell, 100.0, -12.0, 16.0, 100.0)]
    [InlineData(FilterType.LowShelf, 200.0, 6.0, 0.707, 200.0)]
    [InlineData(FilterType.HighShelf, 6000.0, -6.0, 0.707, 6000.0)]
    [InlineData(FilterType.LowCut, 100.0, 0.0, 0.707, 100.0)]
    [InlineData(FilterType.HighCut, 8000.0, 0.0, 0.707, 8000.0)]
    [InlineData(FilterType.BandPass, 1000.0, 0.0, 4.0, 1000.0)]
    [InlineData(FilterType.AllPass, 1000.0, 0.0, 2.0, 1000.0)]
    [InlineData(FilterType.Bell, 5000.0, -6.0, 2.0, 3000.0)]
    public void RunningSection_MatchesAnalyticResponse(
        FilterType type, double f0, double gainDb, double q, double probeHz)
    {
        int bin = (int)Math.Round(probeHz * Window / Fs);
        if (bin < 1) bin = 1;
        double exactProbe = bin * Fs / Window;

        var c = SvfCoefficients.For(type, f0, gainDb, q, Fs);
        double expected = c.MagnitudeDb(exactProbe, Fs);
        double measured = MeasureDb(type, f0, gainDb, q, bin);

        Assert.True(Math.Abs(measured - expected) < 0.02,
            $"{type} @{f0}Hz g={gainDb} Q={q}: measured {measured:F4} dB, " +
            $"analytic {expected:F4} dB at {exactProbe:F2} Hz");
    }

    [Fact]
    public void Reset_ClearsState()
    {
        var c = SvfCoefficients.For(FilterType.Bell, 1000.0, 12.0, 4.0, Fs);
        var s = new SvfSection();
        for (int i = 0; i < 100; i++) s.Process(in c, 1.0);
        s.Reset();
        Assert.Equal(0.0, s.Process(in c, 0.0), 12);
    }
}
