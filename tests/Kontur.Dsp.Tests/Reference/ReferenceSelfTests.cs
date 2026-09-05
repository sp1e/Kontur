using Kontur.Dsp;
using Xunit;

namespace Kontur.Dsp.Tests.Reference;

/// <summary>Asserts facts true by each filter's definition, so a mistake in the oracle cannot
/// hide behind the thing it is supposed to be checking.</summary>
public class ReferenceSelfTests
{
    private const double Fs = 48000.0;

    [Theory]
    [InlineData(6.0)]
    [InlineData(12.0)]
    [InlineData(-12.0)]
    public void Bell_HitsExactGainAtCentre(double gainDb)
    {
        var q = RbjBiquad.For(FilterType.Bell, 1000.0, gainDb, 2.0, Fs);
        Assert.Equal(gainDb, BiquadResponse.MagnitudeDb(q, 1000.0, Fs), 6);
    }

    [Theory]
    [InlineData(6.0)]
    [InlineData(-12.0)]
    public void Shelves_HitHalfGainAtCorner(double gainDb)
    {
        var lo = RbjBiquad.For(FilterType.LowShelf, 200.0, gainDb, 0.707, Fs);
        var hi = RbjBiquad.For(FilterType.HighShelf, 6000.0, gainDb, 0.707, Fs);
        Assert.Equal(gainDb / 2.0, BiquadResponse.MagnitudeDb(lo, 200.0, Fs), 6);
        Assert.Equal(gainDb / 2.0, BiquadResponse.MagnitudeDb(hi, 6000.0, Fs), 6);
    }

    [Fact]
    public void Cuts_AreMinus3dBAtCornerWithButterworthQ()
    {
        var lc = RbjBiquad.For(FilterType.LowCut, 100.0, 0.0, 0.70710678, Fs);
        var hc = RbjBiquad.For(FilterType.HighCut, 8000.0, 0.0, 0.70710678, Fs);
        Assert.Equal(-3.0103, BiquadResponse.MagnitudeDb(lc, 100.0, Fs), 3);
        Assert.Equal(-3.0103, BiquadResponse.MagnitudeDb(hc, 8000.0, Fs), 3);
    }

    [Fact]
    public void BandPass_IsUnityAtCentreForEveryQ()
    {
        foreach (double q in new[] { 0.707, 1.4, 4.0, 16.0, 40.0 })
        {
            var b = RbjBiquad.For(FilterType.BandPass, 1000.0, 0.0, q, Fs);
            Assert.Equal(0.0, BiquadResponse.MagnitudeDb(b, 1000.0, Fs), 6);
        }
    }

    [Fact]
    public void AllPass_IsUnityEverywhere()
    {
        var ap = RbjBiquad.For(FilterType.AllPass, 1000.0, 0.0, 2.0, Fs);
        foreach (double f in new[] { 20.0, 200.0, 1000.0, 5000.0, 18000.0 })
        {
            Assert.Equal(0.0, BiquadResponse.MagnitudeDb(ap, f, Fs), 6);
        }
    }

    [Fact]
    public void Notch_FallsBelowTheNullFloorAtCentre()
    {
        var n = RbjBiquad.For(FilterType.Notch, 1000.0, 0.0, 4.0, Fs);
        Assert.True(BiquadResponse.MagnitudeLinear(n, 1000.0, Fs) < BiquadResponse.NullFloorLinear);
    }

    [Fact]
    public void ZeroGain_IsUnityForGainedTypes()
    {
        foreach (var t in new[] { FilterType.Bell, FilterType.LowShelf, FilterType.HighShelf })
        {
            var q = RbjBiquad.For(t, 1000.0, 0.0, 1.0, Fs);
            foreach (double f in new[] { 50.0, 1000.0, 15000.0 })
            {
                Assert.Equal(0.0, BiquadResponse.MagnitudeDb(q, f, Fs), 9);
            }
        }
    }
}
