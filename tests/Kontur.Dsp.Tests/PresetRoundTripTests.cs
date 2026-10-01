using System;
using System.Linq;
using Kontur.Dsp;
using Kontur.Dsp.Measurement;
using Xunit;

namespace Kontur.Dsp.Tests;

public class PresetRoundTripTests
{
    [Fact]
    public void Export_ThenImport_KeepsTheResponse()
    {
        var bands = new[]
        {
            BandParameters.Default(80.0) with { Type = FilterType.LowShelf, GainDb = 4.0, Q = 0.7 },
            BandParameters.Default(2500.0) with { GainDb = -3.5, Q = 2.4 },
            BandParameters.Default(25.0) with { Type = FilterType.LowCut, SlopeDbPerOct = 24 },
            BandParameters.Default(9000.0) with { GainDb = 2.0, Q = 1.0, Routing = ChannelRouting.Left },
        };
        string text = PresetWriter.Write(-4.0, bands, bands.Length);
        var back = PresetParser.Parse(text);

        Assert.Equal(-4.0, back.PreampDb, 9);
        Assert.Equal(4, back.Bands.Count);
        Assert.Equal(0, back.Skipped);
        Assert.Equal(24, back.Bands[2].SlopeDbPerOct);
        Assert.Equal(ChannelRouting.Left, back.Bands[3].Routing);
        Assert.Equal(ChannelRouting.Stereo, back.Bands[0].Routing);

        var a = new EqEngine { SampleRate = 48000.0, BandCount = 4 };
        var b = new EqEngine { SampleRate = 48000.0, BandCount = 4 };
        for (int i = 0; i < 4; i++)
        {
            a.SetBand(i, bands[i] with { Routing = ChannelRouting.Stereo });
            b.SetBand(i, back.Bands[i] with { Routing = ChannelRouting.Stereo });
        }
        for (int i = 0; i < 100; i++)
        {
            double f = 20.0 * Math.Pow(1000.0, i / 99.0);
            Assert.Equal(a.MagnitudeDb(f), b.MagnitudeDb(f), 1);
        }
    }

    [Fact]
    public void MidSideAndOddCuts_AreCommentedNotApproximated()
    {
        var bands = new[]
        {
            BandParameters.Default(200.0) with { GainDb = 3.0, Routing = ChannelRouting.Side },
            BandParameters.Default(30.0) with { Type = FilterType.LowCut, SlopeDbPerOct = 18 },
        };
        string text = PresetWriter.Write(0.0, bands, 2);
        Assert.Equal(2, text.Split('\n').Count(l => l.StartsWith("# skipped:", StringComparison.Ordinal)));
        Assert.Empty(PresetParser.Parse(text).Bands);
    }
}
