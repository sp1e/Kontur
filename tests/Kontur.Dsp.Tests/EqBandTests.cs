using System;
using Kontur.Dsp;
using Xunit;

namespace Kontur.Dsp.Tests;

public class EqBandTests
{
    private const double Fs = 48000.0;

    private static EqBand Band(BandParameters p)
    {
        var b = new EqBand();
        b.SetParameters(in p, Fs);
        return b;
    }

    [Fact]
    public void Bell_ReportsItsGainAtCentre()
    {
        var b = Band(BandParameters.Default() with { GainDb = -6.0, Q = 2.0 });
        Assert.Equal(-6.0, b.MagnitudeDb(1000.0), 6);
    }

    [Fact]
    public void Tilt_FallsLowAndRisesHigh()
    {
        var b = Band(BandParameters.Default() with
        {
            Type = FilterType.Tilt,
            FrequencyHz = 1000.0,
            GainDb = 6.0,
            Q = 0.5,
        });
        Assert.True(b.MagnitudeDb(20.0) < -2.4, $"low end was {b.MagnitudeDb(20.0):F2} dB");
        Assert.True(b.MagnitudeDb(20000.0) > 2.4, $"high end was {b.MagnitudeDb(20000.0):F2} dB");
        Assert.Equal(0.0, b.MagnitudeDb(1000.0), 3);
    }

    [Fact]
    public void Cut_SlopeSteepensWithSetting()
    {
        double At(int slope)
        {
            var b = Band(BandParameters.Default() with
            {
                Type = FilterType.LowCut,
                FrequencyHz = 1000.0,
                SlopeDbPerOct = slope,
            });
            return b.MagnitudeDb(250.0);
        }

        double s12 = At(12), s24 = At(24), s48 = At(48);
        Assert.True(s24 < s12 - 10, $"24 dB/oct ({s24:F1}) should cut far more than 12 ({s12:F1})");
        Assert.True(s48 < s24 - 10, $"48 dB/oct ({s48:F1}) should cut far more than 24 ({s24:F1})");
    }

    [Fact]
    public void Bypassed_AndDisabled_AreInactiveAndFlat()
    {
        var bypassed = Band(BandParameters.Default() with { GainDb = 12.0, Bypassed = true });
        var disabled = Band(BandParameters.Default() with { GainDb = 12.0, Enabled = false });
        Assert.False(bypassed.IsActive);
        Assert.False(disabled.IsActive);
        Assert.Equal(0.0, bypassed.MagnitudeDb(1000.0), 9);
        Assert.Equal(0.0, disabled.MagnitudeDb(1000.0), 9);
    }

    [Fact]
    public void ZeroGainBell_PassesSignalUnchanged()
    {
        var b = Band(BandParameters.Default());
        for (int i = 0; i < 1000; i++)
        {
            double x = Math.Sin(i * 0.05);
            Assert.Equal(x, b.ProcessSample(x, 0), 9);
        }
    }

    [Fact]
    public void Channels_DoNotShareState()
    {
        var b = Band(BandParameters.Default() with { GainDb = 12.0, Q = 4.0 });
        for (int i = 0; i < 500; i++) b.ProcessSample(Math.Sin(i * 0.13), 0);
        for (int i = 0; i < 500; i++)
        {
            Assert.Equal(0.0, b.ProcessSample(0.0, 1), 12);
        }
    }
}
