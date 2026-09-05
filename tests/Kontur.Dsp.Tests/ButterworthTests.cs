using System;
using Kontur.Dsp;
using Xunit;

namespace Kontur.Dsp.Tests;

public class ButterworthTests
{
    [Theory]
    [InlineData(6, 1, true, 0)]
    [InlineData(12, 2, false, 1)]
    [InlineData(18, 3, true, 1)]
    [InlineData(24, 4, false, 2)]
    [InlineData(48, 8, false, 4)]
    [InlineData(96, 16, false, 8)]
    public void Order_AndSectionCounts(int slope, int order, bool firstOrder, int biquads)
    {
        Assert.Equal(order, Butterworth.Order(slope));
        Assert.Equal(firstOrder, Butterworth.HasFirstOrderSection(slope));
        Assert.Equal(biquads, Butterworth.BiquadSectionCount(slope));
    }

    [Fact]
    public void FillQ_MatchesKnownButterworthValues()
    {
        Span<double> q2 = stackalloc double[1];
        Butterworth.FillQ(q2, 12);
        Assert.Equal(0.70711, q2[0], 5);

        Span<double> q4 = stackalloc double[2];
        Butterworth.FillQ(q4, 24);
        Assert.Equal(0.54120, q4[0], 5);
        Assert.Equal(1.30656, q4[1], 5);

        Span<double> q8 = stackalloc double[4];
        Butterworth.FillQ(q8, 48);
        // 1/(2 cos(pi/16)) = 0.5097956; rounds to 0.50980 at five places, not 0.50979.
        Assert.Equal(0.50980, q8[0], 5);
        Assert.Equal(0.60134, q8[1], 5);
        Assert.Equal(0.89998, q8[2], 5);
        Assert.Equal(2.56292, q8[3], 5);
    }

    [Fact]
    public void EveryValidSlope_FitsWithinMaxSections()
    {
        foreach (int slope in new[] { 6, 12, 18, 24, 36, 48, 72, 96 })
        {
            Assert.True(Butterworth.IsValidSlope(slope));
            Assert.True(Butterworth.BiquadSectionCount(slope) <= Butterworth.MaxSections);
        }
        Assert.False(Butterworth.IsValidSlope(30));
    }

    [Fact]
    public void CascadedCut_IsMinus3dBAtCorner()
    {
        // A Butterworth cascade is -3.0103 dB at its corner regardless of order.
        const double fs = 48000.0;
        const double f0 = 1000.0;
        Span<double> qs = stackalloc double[Butterworth.MaxSections];
        foreach (int slope in new[] { 12, 24, 48 })
        {
            Butterworth.FillQ(qs, slope);
            double db = 0.0;
            for (int i = 0; i < Butterworth.BiquadSectionCount(slope); i++)
            {
                db += SvfCoefficients.For(FilterType.LowCut, f0, 0.0, qs[i], fs).MagnitudeDb(f0, fs);
            }
            Assert.Equal(-3.0103, db, 3);
        }
    }
}
