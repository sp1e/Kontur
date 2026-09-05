using System;
using System.Collections.Generic;
using Kontur.Dsp;
using Kontur.Dsp.Tests.Reference;
using Xunit;

namespace Kontur.Dsp.Tests;

/// <summary>Every primitive's magnitude response against the independently-derived RBJ
/// cookbook, across the spec's grid. This is the test that catches a wrong coefficient formula
/// before it ever reaches audio.</summary>
public class GoldenVectorTests
{
    private static readonly double[] F0 = { 20, 50, 100, 500, 1000, 5000, 10000, 18000 };
    private static readonly double[] Gains = { -24, -12, -6, 0, 6, 12, 24 };
    private static readonly double[] Qs = { 0.3, 0.707, 1.4, 4, 16, 40 };
    private static readonly double[] Rates = { 44100, 48000, 96000, 192000 };

    private const double TolInBand = 0.01;

    public static IEnumerable<object[]> GainedTypes()
    {
        yield return new object[] { FilterType.Bell };
        yield return new object[] { FilterType.LowShelf };
        yield return new object[] { FilterType.HighShelf };
    }

    public static IEnumerable<object[]> UngainedTypes()
    {
        yield return new object[] { FilterType.LowCut };
        yield return new object[] { FilterType.HighCut };
        yield return new object[] { FilterType.BandPass };
        yield return new object[] { FilterType.Notch };
        yield return new object[] { FilterType.AllPass };
    }

    [Theory]
    [MemberData(nameof(GainedTypes))]
    public void GainedType_MatchesReference(FilterType type) => SweepType(type, Gains);

    [Theory]
    [MemberData(nameof(UngainedTypes))]
    public void UngainedType_MatchesReference(FilterType type) => SweepType(type, new[] { 0.0 });

    private static void SweepType(FilterType type, double[] gains)
    {
        double worst = 0.0;
        string worstCell = "none";

        foreach (double fs in Rates)
        {
            foreach (double f0 in F0)
            {
                if (f0 >= fs * 0.49) continue;
                foreach (double gain in gains)
                {
                    foreach (double q in Qs)
                    {
                        var svf = SvfCoefficients.For(type, f0, gain, q, fs);
                        var rbj = RbjBiquad.For(type, f0, gain, q, fs);

                        for (int i = 0; i < 200; i++)
                        {
                            double probe = 20.0 * Math.Pow(fs * 0.45 / 20.0, i / 199.0);
                            double lSvf = svf.MagnitudeLinear(probe, fs);
                            double lRbj = BiquadResponse.MagnitudeLinear(rbj, probe, fs);

                            // Nulls are infinitely deep; a dB difference there is an artefact.
                            if (lSvf < BiquadResponse.NullFloorLinear ||
                                lRbj < BiquadResponse.NullFloorLinear) continue;

                            double diff = Math.Abs(20 * Math.Log10(lSvf) - 20 * Math.Log10(lRbj));
                            if (diff > worst)
                            {
                                worst = diff;
                                worstCell = $"fs={fs} f0={f0} gain={gain} Q={q} probe={probe:F1}Hz";
                            }
                        }
                    }
                }
            }
        }

        Assert.True(worst <= TolInBand,
            $"{type}: worst deviation {worst:E3} dB exceeds {TolInBand} dB at {worstCell}. " +
            "Measured headroom during design was 1.34e-07 dB, so this indicates an " +
            "implementation error, not a tolerance that needs widening.");
    }

    [Fact]
    public void BandPass_PeakIsUnityNotQ()
    {
        // The defect this guards: m1 = 1 gives peak gain = Q, a 32 dB jump at Q = 40.
        foreach (double q in Qs)
        {
            var c = SvfCoefficients.For(FilterType.BandPass, 1000.0, 0.0, q, 48000.0);
            Assert.Equal(0.0, c.MagnitudeDb(1000.0, 48000.0), 6);
        }
    }

    [Fact]
    public void ZeroGain_IsExactlyUnity()
    {
        foreach (var t in new[] { FilterType.Bell, FilterType.LowShelf, FilterType.HighShelf })
        {
            var c = SvfCoefficients.For(t, 1000.0, 0.0, 1.0, 48000.0);
            foreach (double f in new[] { 20.0, 1000.0, 20000.0 })
            {
                Assert.Equal(0.0, c.MagnitudeDb(f, 48000.0), 9);
            }
        }
    }
}
