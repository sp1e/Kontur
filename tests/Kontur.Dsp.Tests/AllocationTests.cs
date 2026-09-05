using System;
using Kontur.Dsp;
using Xunit;

namespace Kontur.Dsp.Tests;

/// <summary>Zero allocation on the process path is a testable property, not an aspiration.
/// At a 3 ms buffer, one allocation per block is a GC pause in the audio thread.</summary>
public class AllocationTests
{
    [Fact]
    public void ProcessBlock_AllocatesNothing()
    {
        var e = new EqEngine { SampleRate = 48000.0, BandCount = 20 };
        for (int i = 0; i < 20; i++)
        {
            e.SetBand(i, BandParameters.Default() with
            {
                FrequencyHz = 30.0 * Math.Pow(1.35, i),
                GainDb = i % 2 == 0 ? 3.0 : -3.0,
                Q = 1.0 + i * 0.2,
                Routing = (ChannelRouting)(i % 5),
                Type = (FilterType)(i % 9),
                SlopeDbPerOct = 24,
            });
        }

        var l = new double[512];
        var r = new double[512];
        for (int i = 0; i < 512; i++)
        {
            l[i] = Math.Sin(i * 0.07);
            r[i] = Math.Cos(i * 0.07);
        }

        e.ProcessBlock(l, r);
        e.ProcessBlock(l, r);

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int k = 0; k < 100; k++) e.ProcessBlock(l, r);
        long after = GC.GetAllocatedBytesForCurrentThread();

        Assert.Equal(0, after - before);
    }

    [Fact]
    public void MagnitudeDb_AllocatesNothing()
    {
        var e = new EqEngine { SampleRate = 48000.0, BandCount = 8 };
        for (int i = 0; i < 8; i++)
        {
            e.SetBand(i, BandParameters.Default() with { FrequencyHz = 100.0 * (i + 1), GainDb = 2.0 });
        }

        e.MagnitudeDb(1000.0);

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 512; i++) e.MagnitudeDb(20.0 * Math.Pow(1000.0, i / 511.0));
        long after = GC.GetAllocatedBytesForCurrentThread();

        Assert.Equal(0, after - before);
    }
}
