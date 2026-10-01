using System;
using Kontur.Audio;
using Kontur.Dsp;
using Xunit;

namespace Kontur.Audio.Tests;

public class EqChainTests
{
    static ChainState State(double gain, int graphicCount = 0, bool bypass = false, double preamp = 0.0)
    {
        var p = new BandParameters[EqEngine.MaxBands];
        for (int i = 0; i < p.Length; i++) p[i] = BandParameters.Default();
        p[0] = BandParameters.Default(1000.0) with { GainDb = gain, Q = 1.0 };
        var g = new BandParameters[EqChain.GraphicCapacity];
        for (int i = 0; i < g.Length; i++) g[i] = GraphicBands.Band(31, i, 0.0);
        if (graphicCount > 0) g[17] = GraphicBands.Band(31, 17, 6.0);
        return new ChainState(p, 1, g, graphicCount, preamp, bypass);
    }

    static double GainAt1k(EqChain chain)
    {
        // Steady-state amplitude of a 1 kHz sine after the chain.
        const int n = 48000;
        var l = new double[n];
        var r = new double[n];
        for (int i = 0; i < n; i++) l[i] = r[i] = Math.Sin(2.0 * Math.PI * 1000.0 * i / 48000.0);
        chain.Process(l, r);
        double peak = 0.0;
        for (int i = n / 2; i < n; i++) peak = Math.Max(peak, Math.Abs(l[i]));
        return 20.0 * Math.Log10(peak);
    }

    [Fact]
    public void Publish_TakesEffectOnTheNextBlock()
    {
        var chain = new EqChain { SampleRate = 48000.0 };
        Assert.Equal(0.0, GainAt1k(chain), 1);
        chain.Publish(State(6.0));
        Assert.Equal(6.0, GainAt1k(chain), 1);
    }

    [Fact]
    public void LatestPublishWins()
    {
        var chain = new EqChain { SampleRate = 48000.0 };
        chain.Publish(State(6.0));
        chain.Publish(State(-4.0));
        Assert.Equal(-4.0, GainAt1k(chain), 1);
    }

    [Fact]
    public void GraphicBankRunsInSeriesAfterParametric()
    {
        var chain = new EqChain { SampleRate = 48000.0 };
        chain.Publish(State(3.0, graphicCount: 31, preamp: -2.0));
        Assert.Equal(3.0 + 6.0 - 2.0, GainAt1k(chain), 1);
    }

    [Fact]
    public void Bypass_SilencesBothStages()
    {
        var chain = new EqChain { SampleRate = 48000.0 };
        chain.Publish(State(6.0, graphicCount: 31, bypass: true, preamp: -3.0));
        Assert.Equal(0.0, GainAt1k(chain), 2);
    }

    [Fact]
    public void Process_AllocatesNothingWithOrWithoutAPendingState()
    {
        var chain = new EqChain { SampleRate = 48000.0 };
        var s = State(6.0, graphicCount: 31);
        var l = new double[512];
        var r = new double[512];
        chain.Publish(s);
        chain.Process(l, r);
        chain.Process(l, r);

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int k = 0; k < 50; k++)
        {
            chain.Publish(s);
            chain.Process(l, r);
        }
        long after = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0, after - before);
    }
}
