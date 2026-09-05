using System;
using Kontur.Dsp;
using Xunit;

namespace Kontur.Dsp.Tests;

public class EqEngineTests
{
    private static EqEngine Engine(params BandParameters[] bands)
    {
        var e = new EqEngine { SampleRate = 48000.0, BandCount = bands.Length };
        for (int i = 0; i < bands.Length; i++) e.SetBand(i, in bands[i]);
        return e;
    }

    [Fact]
    public void CompositeResponse_IsTheSumOfBands()
    {
        var e = Engine(
            BandParameters.Default() with { FrequencyHz = 100.0, GainDb = 6.0, Q = 1.0 },
            BandParameters.Default() with { FrequencyHz = 5000.0, GainDb = -4.0, Q = 2.0 });

        var p0 = e.GetBand(0);
        var p1 = e.GetBand(1);
        var b0 = new EqBand();
        b0.SetParameters(in p0, 48000.0);
        var b1 = new EqBand();
        b1.SetParameters(in p1, 48000.0);

        foreach (double f in new[] { 50.0, 100.0, 1000.0, 5000.0, 15000.0 })
        {
            Assert.Equal(b0.MagnitudeDb(f) + b1.MagnitudeDb(f), e.MagnitudeDb(f), 9);
        }
    }

    [Fact]
    public void Bypass_IsBitIdentical()
    {
        var e = Engine(BandParameters.Default() with { GainDb = 12.0, Q = 3.0 });
        e.Bypassed = true;
        var l = new double[256];
        var r = new double[256];
        var lc = new double[256];
        var rc = new double[256];
        for (int i = 0; i < 256; i++)
        {
            l[i] = lc[i] = Math.Sin(i * 0.1);
            r[i] = rc[i] = Math.Cos(i * 0.1);
        }
        e.ProcessBlock(l, r);
        for (int i = 0; i < 256; i++)
        {
            Assert.Equal(lc[i], l[i]);
            Assert.Equal(rc[i], r[i]);
        }
    }

    [Fact]
    public void AllBandsFlat_LeavesSignalEssentiallyUntouched()
    {
        var e = Engine(BandParameters.Default(), BandParameters.Default() with { FrequencyHz = 400.0 });
        var l = new double[4096];
        var r = new double[4096];
        var lc = new double[4096];
        for (int i = 0; i < l.Length; i++)
        {
            l[i] = lc[i] = Math.Sin(i * 0.03);
            r[i] = l[i];
        }
        e.ProcessBlock(l, r);
        double worst = 0.0;
        for (int i = 0; i < l.Length; i++) worst = Math.Max(worst, Math.Abs(l[i] - lc[i]));
        Assert.True(worst < 1e-7, $"flat chain altered the signal by {worst:E3}");
    }

    [Fact]
    public void Solo_SilencesTheOtherBands()
    {
        var e = Engine(
            BandParameters.Default() with { FrequencyHz = 100.0, GainDb = 6.0 },
            BandParameters.Default() with { FrequencyHz = 5000.0, GainDb = -6.0, Soloed = true });
        Assert.Equal(-6.0, e.MagnitudeDb(5000.0), 6);
        Assert.True(Math.Abs(e.MagnitudeDb(100.0)) < 0.5, "the un-soloed band should not contribute");
    }

    [Fact]
    public void Stereo_SilentChannelStaysSilent()
    {
        var e = Engine(BandParameters.Default() with { GainDb = 12.0, Q = 4.0 });
        var l = new double[512];
        var r = new double[512];
        for (int i = 0; i < 512; i++)
        {
            l[i] = Math.Sin(i * 0.13);
            r[i] = 0.0;
        }
        e.ProcessBlock(l, r);
        for (int i = 0; i < 512; i++) Assert.Equal(0.0, r[i], 12);
    }

    [Fact]
    public void AutoPreamp_CancelsTheCurvePeak()
    {
        var e = Engine(BandParameters.Default() with { GainDb = 9.0, Q = 1.0 });
        double preamp = e.AutoPreampDb();
        Assert.True(preamp < 0.0);
        e.PreampDb = preamp;
        for (int i = 0; i < 512; i++)
        {
            Assert.True(e.MagnitudeDb(20.0 * Math.Pow(1000.0, i / 511.0)) <= 1e-6);
        }
    }

    [Fact]
    public void AutoPreamp_IsZeroForACutOnlyCurve()
    {
        var e = Engine(BandParameters.Default() with { GainDb = -9.0, Q = 1.0 });
        Assert.Equal(0.0, e.AutoPreampDb(), 9);
    }
}
