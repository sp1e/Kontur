using System;
using System.Threading;
using Kontur.Dsp;

namespace Kontur.Audio;

/// <summary>Everything the audio thread needs, frozen. The UI builds a new one per change and
/// never touches it again, so the audio thread can read it without a lock.</summary>
public sealed class ChainState
{
    public ChainState(BandParameters[] parametric, int parametricCount,
                      BandParameters[] graphic, int graphicCount,
                      double preampDb, bool bypassed)
    {
        Parametric = (BandParameters[])parametric.Clone();
        ParametricCount = parametricCount;
        Graphic = (BandParameters[])graphic.Clone();
        GraphicCount = graphicCount;
        PreampDb = preampDb;
        Bypassed = bypassed;
    }

    public BandParameters[] Parametric { get; }
    public int ParametricCount { get; }
    public BandParameters[] Graphic { get; }
    public int GraphicCount { get; }
    public double PreampDb { get; }
    public bool Bypassed { get; }
}

/// <summary>The audio-side signal path: preamp and parametric bands, then the graphic bank.
/// Parameter changes arrive as a published ChainState and are applied at the start of the next
/// block - latest wins, so a fast drag costs one coefficient update per block, not per mouse
/// event. Only bands whose parameters changed are recomputed.</summary>
public sealed class EqChain
{
    public const int GraphicCapacity = 31;

    ChainState? _pending;

    public EqEngine Parametric { get; } = new EqEngine { Smoothing = true };

    public EqEngine Graphic { get; } = new EqEngine(GraphicCapacity) { Smoothing = true };

    public double SampleRate
    {
        get => Parametric.SampleRate;
        set
        {
            Parametric.SampleRate = value;
            Graphic.SampleRate = value;
        }
    }

    /// <summary>UI thread. Never blocks.</summary>
    public void Publish(ChainState state) => Volatile.Write(ref _pending, state);

    /// <summary>Audio thread.</summary>
    public void Process(Span<double> left, Span<double> right)
    {
        var s = Interlocked.Exchange(ref _pending, null);
        if (s is not null) Apply(s);
        Parametric.ProcessBlock(left, right);
        Graphic.ProcessBlock(left, right);
    }

    void Apply(ChainState s)
    {
        Parametric.Bypassed = s.Bypassed;
        Graphic.Bypassed = s.Bypassed;
        Parametric.PreampDb = s.PreampDb;
        Sync(Parametric, s.Parametric, s.ParametricCount);
        Sync(Graphic, s.Graphic, s.GraphicCount);
    }

    static void Sync(EqEngine engine, BandParameters[] bands, int count)
    {
        int n = Math.Min(bands.Length, engine.Capacity);
        for (int i = 0; i < n; i++)
        {
            var want = bands[i].Clamped(engine.SampleRate);
            if (!engine.GetBand(i).Equals(want)) engine.SetBand(i, in want);
        }
        engine.BandCount = count;
    }
}
