using System;
using Kontur.Dsp;
using Xunit;

namespace Kontur.Dsp.Tests;

public class GraphicTests
{
    [Theory]
    [InlineData(10, 31.25, 16000.0)]
    [InlineData(15, 24.80, 16000.0)]
    [InlineData(20, 31.25, 22627.4)]
    [InlineData(31, 19.69, 20158.7)]
    public void Frequencies_SpanTheIsoSeries(int resolution, double first, double last)
    {
        var f = GraphicBands.Frequencies(resolution);
        Assert.Equal(resolution, f.Length);
        Assert.Equal(resolution, GraphicBands.Labels(resolution).Length);
        Assert.Equal(first, f[0], 1);
        Assert.Equal(last, f[^1], 0);
        Assert.Equal(1000.0, Array.Find(f, x => Math.Abs(x - 1000.0) < 1e-6), 6);
    }

    [Theory]
    [InlineData(10, 1.4142)]
    [InlineData(15, 2.145)]
    [InlineData(20, 2.8710)]
    [InlineData(31, 4.318)]
    public void Q_IsConstantQForTheBandwidth(int resolution, double q)
    {
        Assert.Equal(q, GraphicBands.Q(resolution), 3);
    }

    [Fact]
    public void Band_ClampsToFaderRange()
    {
        Assert.Equal(12.0, GraphicBands.Band(31, 0, 40.0).GainDb);
        Assert.Equal(-12.0, GraphicBands.Band(31, 0, -40.0).GainDb);
    }

    [Fact]
    public void EngineCapacity_HoldsAThirdOctaveBank()
    {
        var e = new EqEngine(31) { SampleRate = 48000.0, BandCount = 40 };
        Assert.Equal(31, e.Capacity);
        Assert.Equal(31, e.BandCount);
        e.SetBand(30, GraphicBands.Band(31, 30, 6.0));
        Assert.Equal(6.0, e.GetBand(30).GainDb);
        Assert.Equal(EqEngine.MaxBands, new EqEngine().Capacity);
    }

    [Theory]
    [InlineData(10)]
    [InlineData(31)]
    public void Match_ReproducesABroadCurveAtTheCentres(int resolution)
    {
        // A broad target: +4 dB shelf-like rise below 100 Hz, -3 dB dip around 3 kHz.
        Func<double, double> target = f =>
            4.0 / (1.0 + Math.Pow(f / 100.0, 2)) - 3.0 * Math.Exp(-Math.Pow(Math.Log2(f / 3000.0), 2));

        var gains = GraphicFit.Match(target, resolution, 48000.0);
        var bank = new EqEngine(resolution) { SampleRate = 48000.0, BandCount = resolution };
        for (int i = 0; i < resolution; i++) bank.SetBand(i, GraphicBands.Band(resolution, i, gains[i]));

        // Between the centres too, not just at them: that is where centre-matching ripples.
        double worst = 0.0;
        for (int i = 0; i < 400; i++)
        {
            double f = 40.0 * Math.Pow(12000.0 / 40.0, i / 399.0);
            worst = Math.Max(worst, Math.Abs(bank.MagnitudeDb(f) - target(f)));
        }
        Assert.InRange(worst, 0.0, resolution == 31 ? 0.5 : 1.0);
    }

    [Fact]
    public void Match_TwoParametricBells_StaysSmooth()
    {
        var p = new EqEngine { SampleRate = 48000.0, BandCount = 2 };
        p.SetBand(0, BandParameters.Default(113.0) with { GainDb = 6.0, Q = 1.0 });
        p.SetBand(1, BandParameters.Default(900.0) with { GainDb = -8.0, Q = 1.0 });

        var gains = GraphicFit.Match(p.MagnitudeDb, 31, 48000.0);
        var bank = new EqEngine(31) { SampleRate = 48000.0, BandCount = 31 };
        for (int i = 0; i < 31; i++) bank.SetBand(i, GraphicBands.Band(31, i, gains[i]));

        double worst = 0.0;
        for (int i = 0; i < 400; i++)
        {
            double f = 30.0 * Math.Pow(15000.0 / 30.0, i / 399.0);
            worst = Math.Max(worst, Math.Abs(bank.MagnitudeDb(f) - p.MagnitudeDb(f)));
        }
        // Measured 1.07 dB, identical at 200 and 3000 iterations: that is the bank's own limit
        // for an 8 dB dip at Q 1, not an unconverged fit.
        Assert.InRange(worst, 0.0, 1.2);
    }
}
