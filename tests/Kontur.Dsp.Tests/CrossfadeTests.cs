using System;
using Kontur.Dsp;
using Xunit;

namespace Kontur.Dsp.Tests;

/// <summary>Spec 4.6: what cannot glide - type, slope, routing, and whether a band is heard at all
/// (enable, per-band bypass, solo, band count) - crossfades over 5 ms instead of switching.
///
/// The bound follows SmoothingTests. A sine of amplitude a at w rad/sample moves at most w*a per
/// sample. An equal-gain raised-cosine fade y = old + (new - old)*g moves g at most pi/2 per fade
/// length, and |new - old| is at most aOld + aNew whatever their phases. So no sample may step
/// more than w*max(aOld, aNew) + (aOld + aNew)*pi/(2*fade), with the same 25 % margin as the
/// smoothing tests. Every case also runs unsmoothed, to show the bound can fail.</summary>
public class CrossfadeTests
{
    const double Fs = 48000.0;
    const double Hz = 100.0;
    const double Amp = 0.5;

    static readonly BandParameters Boost = BandParameters.Default(Hz) with { GainDb = 12.0, Q = 1.0 };
    static readonly BandParameters Other = BandParameters.Default(3000.0) with { GainDb = -6.0, Q = 2.0 };

    static double FadeSamples => EqEngine.BypassFadeMs * 0.001 * Fs;

    /// <summary>Each case: the bands, an optional earlier change, and the change under test.
    /// The "turn on" cases first turn the band off and let it sit: a band that has run before
    /// holds stale state, and switching that back in at once is the click. A band that never ran
    /// starts from rest, which is gentle on its own and proves nothing.</summary>
    static (BandParameters[] Bands, int Count, Action<EqEngine>? Earlier, Action<EqEngine> Change) Case(string name) => name switch
    {
        "disable" => (new[] { Boost }, 1, null, e => e.SetBand(0, Boost with { Enabled = false })),
        "enable" => (new[] { Boost }, 1, e => e.SetBand(0, Boost with { Enabled = false }), e => e.SetBand(0, Boost)),
        "band bypass" => (new[] { Boost }, 1, null, e => e.SetBand(0, Boost with { Bypassed = true })),
        "solo another" => (new[] { Boost, Other }, 2, null, e => e.SetBand(1, Other with { Soloed = true })),
        "unsolo" => (new[] { Boost, Other }, 2, e => e.SetBand(1, Other with { Soloed = true }), e => e.SetBand(1, Other)),
        "type" => (new[] { Boost }, 1, null, e => e.SetBand(0, Boost with { Type = FilterType.Notch })),
        "slope" => (new[] { Boost with { Type = FilterType.HighCut, FrequencyHz = 120.0, SlopeDbPerOct = 6 } }, 1, null,
                    e => e.SetBand(0, Boost with { Type = FilterType.HighCut, FrequencyHz = 120.0, SlopeDbPerOct = 48 })),
        "routing" => (new[] { Boost }, 1, null, e => e.SetBand(0, Boost with { Routing = ChannelRouting.Right })),
        "remove band" => (new[] { Boost }, 1, null, e => e.BandCount = 0),
        "add band" => (new[] { Boost }, 1, e => e.BandCount = 0, e => e.BandCount = 1),
        _ => throw new ArgumentException(name),
    };

    static EqEngine Engine(bool smoothing, BandParameters[] bands, int count)
    {
        var e = new EqEngine { SampleRate = Fs, Smoothing = smoothing };
        for (int i = 0; i < bands.Length; i++) e.SetBand(i, bands[i]);
        e.BandCount = count;
        return e;
    }

    /// <summary>Steady amplitude of the test sine through an engine, from its own curve.</summary>
    static double Amplitude(EqEngine e) => Amp * Math.Pow(10.0, e.MagnitudeDb(Hz) / 20.0);

    /// <summary>Cosine through the engine, change between two blocks, largest step on either
    /// channel from just before the change onward.</summary>
    static double MaxStep(EqEngine e, int block, int from, params (int Block, Action<EqEngine>? Change)[] changes)
    {
        double w = 2.0 * Math.PI * Hz / Fs;
        var l = new double[block];
        var r = new double[block];
        long n = 0;
        double pl = 0.0, pr = 0.0, worst = 0.0;
        int blocks = from + (int)(Fs * 0.05 / block) + 1;

        for (int k = 0; k < blocks; k++)
        {
            foreach (var c in changes) if (c.Block == k) c.Change?.Invoke(e);
            for (int i = 0; i < block; i++, n++) l[i] = r[i] = Amp * Math.Cos(w * n);
            e.ProcessBlock(l, r);
            for (int i = 0; i < block; i++)
            {
                if (k >= from - 1) worst = Math.Max(worst, Math.Max(Math.Abs(l[i] - pl), Math.Abs(r[i] - pr)));
                pl = l[i];
                pr = r[i];
            }
        }
        return worst;
    }

    static double Threshold(double aOld, double aNew)
    {
        double w = 2.0 * Math.PI * Hz / Fs;
        return 1.25 * (w * Math.Max(aOld, aNew) + (aOld + aNew) * Math.PI / 2.0 / FadeSamples);
    }

    [Theory]
    [InlineData("disable")]
    [InlineData("enable")]
    [InlineData("band bypass")]
    [InlineData("solo another")]
    [InlineData("unsolo")]
    [InlineData("type")]
    [InlineData("slope")]
    [InlineData("routing")]
    [InlineData("remove band")]
    [InlineData("add band")]
    public void StructuralChange_Crossfades(string name)
    {
        var (bands, count, earlier, change) = Case(name);

        var before = Engine(false, bands, count);
        earlier?.Invoke(before);
        var after = Engine(false, bands, count);
        earlier?.Invoke(after);
        change(after);
        double threshold = Threshold(Amplitude(before), Amplitude(after));

        // Long runs either side: the start-up fade-in and the earlier change have settled by
        // block 30, and the change under test lands there.
        double smoothed = MaxStep(Engine(true, bands, count), 480, 30, (10, earlier), (30, change));
        double raw = MaxStep(Engine(false, bands, count), 480, 30, (10, earlier), (30, change));
        Assert.True(smoothed < threshold, $"{name}: smoothed step {smoothed:F5} >= bound {threshold:F5}");
        Assert.True(raw > threshold, $"{name}: unsmoothed step {raw:F5} <= bound {threshold:F5} - the case cannot fail");
    }

    [Fact]
    public void ToggleInsideARunningFade_WaitsInsteadOfRestarting()
    {
        // 64-sample blocks: off, on, off again, each before the previous 240-sample fade ends.
        // Restarting mid-fade would drop the old filter's remaining share in one sample.
        var off = Boost with { Enabled = false };
        var toggles = new (int, Action<EqEngine>?)[]
        {
            (200, e => e.SetBand(0, off)),
            (201, e => e.SetBand(0, Boost)),
            (202, e => e.SetBand(0, off)),
        };
        double threshold = Threshold(Amplitude(Engine(false, new[] { Boost }, 1)), Amp);

        double smoothed = MaxStep(Engine(true, new[] { Boost }, 1), 64, 200, toggles);
        double raw = MaxStep(Engine(false, new[] { Boost }, 1), 64, 200, toggles);
        Assert.True(smoothed < threshold, $"smoothed step {smoothed:F5} >= bound {threshold:F5}");
        Assert.True(raw > threshold);
    }

    [Fact]
    public void FadeBetweenIdenticalOutputs_IsTransparent()
    {
        // A 0 dB bell outputs its input exactly, so enabling it changes nothing and the fade must
        // change nothing either. Equal-gain sums to 1 at every point; equal-power (cos + sin)
        // would swell by up to 3 dB here - the reason the spec's equal-power was not used.
        var flat = BandParameters.Default(Hz) with { GainDb = 0.0, Q = 1.0 };
        var e = Engine(true, new[] { flat }, 1);
        var l = new double[64];
        var r = new double[64];
        long n = 0;
        for (int k = 0; k < 40; k++)
        {
            if (k == 10) e.SetBand(0, flat with { Enabled = false });
            if (k == 20) e.SetBand(0, flat);
            for (int i = 0; i < 64; i++, n++) l[i] = r[i] = Math.Sin(0.013 * n);
            e.ProcessBlock(l, r);
            for (int i = 0; i < 64; i++)
            {
                double x = Math.Sin(0.013 * (n - 64 + i));
                Assert.Equal(x, l[i], 12);
                Assert.Equal(x, r[i], 12);
            }
        }
    }

    [Fact]
    public void BandSwitchedBackIn_NeverReplaysOldAudio()
    {
        // A narrow bell rings for Q/(pi*f0) = 51 ms - ten fade lengths. Loud input, switch it
        // off, go silent, switch it on: a band that resumed its old state would ring the old
        // signal into the silence. Switched in from rest, silence in is exact silence out.
        var ringing = BandParameters.Default(Hz) with { GainDb = 12.0, Q = 16.0 };
        var e = Engine(true, new[] { ringing }, 1);
        var l = new double[480];
        var r = new double[480];
        long n = 0;
        for (int k = 0; k < 60; k++)
        {
            if (k == 20) e.SetBand(0, ringing with { Enabled = false });
            if (k == 40) e.SetBand(0, ringing);
            bool loud = k < 30;
            for (int i = 0; i < 480; i++, n++) l[i] = r[i] = loud ? Math.Sin(2.0 * Math.PI * Hz / Fs * n) : 0.0;
            e.ProcessBlock(l, r);
            if (k >= 40)
            {
                Assert.All(l, x => Assert.Equal(0.0, x));
                Assert.All(r, x => Assert.Equal(0.0, x));
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ResetDuringAFade_DoesNotReplayOldAudio(bool changeType)
    {
        var ringing = BandParameters.Default(Hz) with { GainDb = 12.0, Q = 16.0 };
        var e = Engine(true, new[] { ringing }, 1);
        var l = new double[64];
        var r = new double[64];
        long n = 0;
        for (int k = 0; k < 200; k++)
        {
            for (int i = 0; i < l.Length; i++, n++)
                l[i] = r[i] = Math.Cos(2.0 * Math.PI * Hz / Fs * n);
            e.ProcessBlock(l, r);
        }

        e.SetBand(0, changeType
            ? ringing with { Type = FilterType.LowShelf }
            : ringing with { Enabled = false });
        e.ProcessBlock(l, r); // 64 samples into the 240-sample structural fade.
        e.Reset();

        for (int k = 0; k < 10; k++)
        {
            Array.Clear(l);
            Array.Clear(r);
            e.ProcessBlock(l, r);
            Assert.All(l, x => Assert.Equal(0.0, x));
            Assert.All(r, x => Assert.Equal(0.0, x));
        }
    }

    [Fact]
    public void SettledEngine_IsBitIdenticalToAnUnsmoothedOne()
    {
        var bands = new[]
        {
            Boost,
            Other with { Soloed = true },
            BandParameters.Default(8000.0) with { Type = FilterType.HighShelf, GainDb = 4.0, Routing = ChannelRouting.Side },
            BandParameters.Default(40.0) with { Type = FilterType.LowCut, SlopeDbPerOct = 24, Soloed = true },
        };
        var e = Engine(true, new[] { Boost }, 1);
        var l = new double[480];
        var r = new double[480];
        e.ProcessBlock(l, r);
        for (int i = 0; i < bands.Length; i++) e.SetBand(i, bands[i]);
        e.BandCount = bands.Length;
        for (int k = 0; k < 100; k++) e.ProcessBlock(l, r);  // one second: every fade and glide done

        var reference = Engine(false, bands, bands.Length);
        e.Reset();
        reference.Reset();
        var rl = new double[480];
        var rr = new double[480];
        var rng = new Random(7);
        for (int k = 0; k < 4; k++)
        {
            for (int i = 0; i < 480; i++)
            {
                l[i] = rl[i] = rng.NextDouble() - 0.5;
                r[i] = rr[i] = rng.NextDouble() - 0.5;
            }
            e.ProcessBlock(l, r);
            reference.ProcessBlock(rl, rr);
            Assert.Equal(rl, l);
            Assert.Equal(rr, r);
        }
    }

    [Fact]
    public void ProcessBlock_AllocatesNothingWhileFading()
    {
        var e = new EqEngine { SampleRate = Fs, Smoothing = true, BandCount = 20 };
        var l = new double[128];
        var r = new double[128];
        e.ProcessBlock(l, r);

        var types = new[] { FilterType.Bell, FilterType.LowShelf, FilterType.Notch, FilterType.LowCut };
        var routes = new[] { ChannelRouting.Stereo, ChannelRouting.Mid, ChannelRouting.Side, ChannelRouting.Left };
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int k = 0; k < 200; k++)
        {
            for (int i = 0; i < 20; i++)
            {
                e.SetBand(i, BandParameters.Default(50.0 * Math.Pow(1.35, i)) with
                {
                    GainDb = 6.0,
                    Type = types[(i + k) % 4],
                    Routing = routes[(i + k / 3) % 4],
                    SlopeDbPerOct = k % 2 == 0 ? 12 : 48,
                    Enabled = (i + k) % 5 != 0,
                    Soloed = k % 7 == i % 7,
                });
            }
            e.BandCount = 12 + k % 9;
            e.ProcessBlock(l, r);
        }
        long after = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0, after - before);
    }

    [Fact]
    public void SmoothingTurnedOnMidStream_ChangesNothing()
    {
        // Nothing about the curve changes, so the output must not either. If the switch leaves the
        // engine believing the band was silent, it fades in from dry and drops 12 dB in one sample.
        var e = Engine(false, new[] { Boost }, 1);
        double a = Amplitude(e);
        double step = MaxStep(e, 480, 30, (30, x => x.Smoothing = true));
        double threshold = Threshold(a, a);
        Assert.True(step < threshold, $"step {step:F5} >= bound {threshold:F5}");

        var switched = Engine(false, new[] { Boost, Other }, 2);
        var reference = Engine(false, new[] { Boost, Other }, 2);
        switched.PreampDb = reference.PreampDb = -6.0;
        AssertSameOutput(switched, reference, 10);
        switched.Smoothing = true;
        AssertSameOutput(switched, reference, 10);
    }

    [Fact]
    public void SmoothingTurnedOffMidGlide_LandsOnTheTarget()
    {
        // "Off" means every change is immediate, so a glide and a fade in progress end at once.
        var gliding = Boost with { FrequencyHz = 400.0, GainDb = -9.0 };
        var fading = Other with { Type = FilterType.Notch };
        var e = Engine(true, new[] { Boost, Other }, 2);
        var l = new double[64];
        var r = new double[64];
        e.ProcessBlock(l, r);
        e.SetBand(0, gliding);
        e.SetBand(1, fading);
        e.PreampDb = -6.0;
        e.ProcessBlock(l, r);  // 64 samples into a 240-sample fade and a 20 ms glide
        e.Smoothing = false;

        var reference = Engine(false, new[] { gliding, fading }, 2);
        reference.PreampDb = -6.0;
        Assert.Equal(reference.MagnitudeDb(Hz), e.MagnitudeDb(Hz));
        e.Reset();
        reference.Reset();
        AssertSameOutput(e, reference, 4);
    }

    [Fact]
    public void SmoothingToggledDuringABypassFade_StaysDry()
    {
        // Off ends the bypass fade at fully dry; on again must not resume it from half wet.
        var e = Engine(true, new[] { Boost }, 1);
        var l = new double[64];
        var r = new double[64];
        for (int k = 0; k < 50; k++)
        {
            Array.Fill(l, Amp);
            Array.Fill(r, Amp);
            e.ProcessBlock(l, r);
        }
        e.Bypassed = true;
        e.ProcessBlock(l, r);
        e.Smoothing = false;
        e.Smoothing = true;

        var rng = new Random(7);
        for (int i = 0; i < 64; i++) l[i] = r[i] = rng.NextDouble() - 0.5;
        var dry = (double[])l.Clone();
        e.ProcessBlock(l, r);
        Assert.Equal(dry, l);
        Assert.Equal(dry, r);
    }

    [Fact]
    public void TogglingSmoothing_AllocatesNothing()
    {
        var e = Engine(true, new[] { Boost, Other }, 2);
        var l = new double[64];
        var r = new double[64];
        e.ProcessBlock(l, r);
        e.Smoothing = false;
        e.Smoothing = true;

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int k = 0; k < 100; k++)
        {
            e.SetBand(0, k % 2 == 0 ? Other : Boost);
            e.ProcessBlock(l, r);
            e.Smoothing = !e.Smoothing;
        }
        long after = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0, after - before);
    }

    /// <summary>The same noise through both engines, compared bit for bit.</summary>
    static void AssertSameOutput(EqEngine e, EqEngine reference, int blocks)
    {
        var rng = new Random(7);
        var l = new double[480];
        var r = new double[480];
        var rl = new double[480];
        var rr = new double[480];
        for (int k = 0; k < blocks; k++)
        {
            for (int i = 0; i < 480; i++)
            {
                l[i] = rl[i] = rng.NextDouble() - 0.5;
                r[i] = rr[i] = rng.NextDouble() - 0.5;
            }
            e.ProcessBlock(l, r);
            reference.ProcessBlock(rl, rr);
            Assert.Equal(rl, l);
            Assert.Equal(rr, r);
        }
    }
}
