using Kontur.Dsp;
using Xunit;

namespace Kontur.Dsp.Tests;

public class CoreTypeTests
{
    [Fact]
    public void Default_IsNeutralBell()
    {
        var p = BandParameters.Default();
        Assert.Equal(FilterType.Bell, p.Type);
        Assert.Equal(1000.0, p.FrequencyHz);
        Assert.Equal(0.0, p.GainDb);
        Assert.True(p.Enabled);
        Assert.False(p.Bypassed);
    }

    [Theory]
    [InlineData(5.0, 10.0)]
    [InlineData(1000.0, 1000.0)]
    [InlineData(30000.0, 23760.0)]
    public void Clamped_ConstrainsFrequency(double input, double expected)
    {
        var p = BandParameters.Default() with { FrequencyHz = input };
        Assert.Equal(expected, p.Clamped(48000.0).FrequencyHz, 6);
    }

    [Fact]
    public void Clamped_ConstrainsGainAndQ()
    {
        var p = BandParameters.Default() with { GainDb = 99.0, Q = 500.0 };
        var c = p.Clamped(48000.0);
        Assert.Equal(BandParameters.MaxGainDb, c.GainDb);
        Assert.Equal(BandParameters.MaxQ, c.Q);
    }
}
