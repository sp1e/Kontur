using System;
using Kontur.Dsp;
using Xunit;

namespace Kontur.Dsp.Tests;

/// <summary>Spec 8.2: any parameter change is click-free. A click is a sample-to-sample step the
/// signal itself cannot make. A sine of amplitude A at w rad/sample never moves more than w*A
/// between samples; whatever the EQ adds on top of that comes from the parameter change, and
/// the smoothing time constant bounds how much of the change can land at one block boundary.
/// Each test runs the same change unsmoothed too, to show the threshold can actually fail.</summary>
public class SmoothingTests
{
    const double Fs = 48000.0;
    const int Block = 480;

    static double BlockAlpha => 1.0 - Math.Exp(-EqEngine.SmoothingBlock / (EqEngine.SmoothingTimeMs * 0.001 * Fs));

    static EqEngine Engine(bool smoothing, BandParameters band)
    {
        var e = new EqEngine { SampleRate = Fs, Smoothing = smoothing };
        e.SetBand(0, band);
        e.BandCount = 1;
        return e;
    }

    /// <summary>Runs a sine through the engine, applies the change between two blocks, and
    /// returns the largest sample-to-sample step seen from just before the change onward.</summary>
    static double MaxStep(EqEngine e, double hz, double amp, Action<EqEngine> change)
    {
        double w = 2.0 * Math.PI * hz / Fs;
        var l = new double[Block];
        var r = new double[Block];
        long n = 0;
        double prev = 0.0;
        double worst = 0.0;

        for (int k = 0; k < 60; k++)
        {
            if (k == 30) change(e);
            // Cosine: the change lands on a waveform peak, where a jump is largest.
            for (int i = 0; i < Block; i++, n++) l[i] = r[i] = amp * Math.Cos(w * n);
            e.ProcessBlock(l, r);
            for (int i = 0; i < Block; i++)
            {
                if (k >= 29) worst = Math.Max(worst, Math.Abs(l[i] - prev));
                prev = l[i];
            }
        }
        return worst;
    }

    [Fact]
    public void GainJump_IsClickFree()
    {
        const double hz = 100.0, amp = 0.5, gain = 12.0;
        var band = BandParameters.Default(hz) with { Q = 1.0 };
        Action<EqEngine> jump = e => e.SetBand(0, band with { GainDb = gain });

        double w = 2.0 * Math.PI * hz / Fs;
        double aFinal = amp * Math.Pow(10.0, gain / 20.0);
        double threshold = 1.25 * (w * aFinal + (aFinal - amp) * BlockAlpha);

        Assert.True(MaxStep(Engine(true, band), hz, amp, jump) < threshold);
        Assert.True(MaxStep(Engine(false, band), hz, amp, jump) > threshold);
    }

    [Fact]
    public void PreampJump_IsClickFree()
    {
        const double hz = 100.0, amp = 0.5;
        var band = BandParameters.Default(hz);
        Action<EqEngine> jump = e => e.PreampDb = -12.0;

        // The preamp glides per sample, so the bound is the one-pole's largest single step.
        double w = 2.0 * Math.PI * hz / Fs;
        double perSample = 1.0 - Math.Exp(-1.0 / (EqEngine.SmoothingTimeMs * 0.001 * Fs));
        double threshold = 1.25 * (w * amp + amp * (1.0 - Math.Pow(10.0, -12.0 / 20.0)) * perSample);

        Assert.True(MaxStep(Engine(true, band), hz, amp, jump) < threshold);
        Assert.True(MaxStep(Engine(false, band), hz, amp, jump) > threshold);
    }

    [Fact]
    public void BypassToggle_CrossfadesInsteadOfJumping()
    {
        const double hz = 100.0, amp = 0.5, gain = 12.0;
        var band = BandParameters.Default(hz) with { GainDb = gain, Q = 1.0 };
        Action<EqEngine> toggle = e => e.Bypassed = true;

        // Raised cosine over the fade: its steepest point moves pi/2 of the gap per fade length.
        double w = 2.0 * Math.PI * hz / Fs;
        double aWet = amp * Math.Pow(10.0, gain / 20.0);
        double fadeSamples = EqEngine.BypassFadeMs * 0.001 * Fs;
        double threshold = 1.25 * (w * aWet + (aWet - amp) * Math.PI / 2.0 / fadeSamples);

        Assert.True(MaxStep(Engine(true, band), hz, amp, toggle) < threshold);
        Assert.True(MaxStep(Engine(false, band), hz, amp, toggle) > threshold);
    }

    [Fact]
    public void Dragging_ABellAcrossTheSpectrum_StepsFarLessThanUnsmoothed()
    {
        // What the UI actually sends: a 60 Hz stream of small moves, here 200 Hz to 4 kHz in a
        // second with +12 dB on a narrow bell - the worst case for zipper noise.
        const double hz = 1000.0, amp = 0.25;
        var band = BandParameters.Default(200.0) with { GainDb = 12.0, Q = 2.0 };

        double Drag(bool smoothing)
        {
            var e = Engine(smoothing, band);
            double w = 2.0 * Math.PI * hz / Fs;
            var l = new double[800];
            var r = new double[800];
            long n = 0;
            double prev = 0.0, worst = 0.0;
            for (int k = 0; k < 90; k++)
            {
                if (k >= 30) e.SetBand(0, band with { FrequencyHz = 200.0 * Math.Pow(20.0, Math.Min(1.0, (k - 30) / 60.0)) });
                for (int i = 0; i < l.Length; i++, n++) l[i] = r[i] = amp * Math.Sin(w * n);
                e.ProcessBlock(l, r);
                for (int i = 0; i < l.Length; i++)
                {
                    if (k >= 29) worst = Math.Max(worst, Math.Abs(l[i] - prev));
                    prev = l[i];
                }
            }
            return worst;
        }

        double steady = 2.0 * Math.PI * hz / Fs * amp * Math.Pow(10.0, 12.0 / 20.0);
        double smoothExcess = Drag(true) - steady;
        double rawExcess = Drag(false) - steady;
        Assert.True(smoothExcess < 0.25 * rawExcess, $"smoothed {smoothExcess:F4} vs unsmoothed {rawExcess:F4}");
    }

    [Fact]
    public void FullyBypassed_IsBitIdentical()
    {
        var e = Engine(true, BandParameters.Default(1000.0) with { GainDb = 9.0 });
        e.PreampDb = -6.0;
        e.Bypassed = true;
        var l = new double[Block];
        var r = new double[Block];
        for (int k = 0; k < 4; k++)
        {
            for (int i = 0; i < Block; i++) l[i] = r[i] = Math.Sin(i * 0.01 + k);
            e.ProcessBlock(l, r);
        }

        var dry = new double[Block];
        for (int i = 0; i < Block; i++) l[i] = r[i] = dry[i] = Math.Sin(i * 0.37);
        e.ProcessBlock(l, r);
        Assert.Equal(dry, l);
        Assert.Equal(dry, r);
    }

    [Fact]
    public void Glide_SettlesExactlyOnTheTarget()
    {
        var start = BandParameters.Default(300.0) with { GainDb = -6.0, Q = 0.7 };
        var target = start with { FrequencyHz = 5000.0, GainDb = 8.0, Q = 3.0 };
        var e = Engine(true, start);
        e.SetBand(0, target);

        var l = new double[Block];
        var r = new double[Block];
        for (int k = 0; k < 100; k++) e.ProcessBlock(l, r);  // one second, fifty time constants

        var reference = Engine(false, target);
        for (int i = 0; i < 64; i++)
        {
            double f = 20.0 * Math.Pow(1000.0, i / 63.0);
            Assert.Equal(reference.MagnitudeDb(f), e.MagnitudeDb(f), 12);
        }
    }

    [Fact]
    public void ProcessBlock_AllocatesNothingWhileGliding()
    {
        var e = new EqEngine { SampleRate = Fs, Smoothing = true, BandCount = 20 };
        var l = new double[512];
        var r = new double[512];
        e.ProcessBlock(l, r);

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int k = 0; k < 100; k++)
        {
            for (int i = 0; i < 20; i++)
            {
                e.SetBand(i, BandParameters.Default(40.0 * Math.Pow(1.4, i) * (1.0 + 0.01 * k)) with { GainDb = k % 7 - 3.0 });
            }
            e.PreampDb = -(k % 5);
            e.Bypassed = k % 13 == 0;
            e.ProcessBlock(l, r);
        }
        long after = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0, after - before);
    }

    [Fact]
    public void SetParameters_KeepsTheFilterState()
    {
        // Re-applying a band's own parameters must not disturb the signal: the TPT SVF exists
        // in this project precisely so state survives coefficient updates.
        var p = BandParameters.Default(500.0) with { GainDb = 6.0, Q = 1.5 };
        var a = new EqBand();
        var b = new EqBand();
        a.SetParameters(in p, Fs);
        b.SetParameters(in p, Fs);
        for (int i = 0; i < 1000; i++)
        {
            double x = Math.Sin(i * 0.05);
            if (i == 500) b.SetParameters(in p, Fs);
            Assert.Equal(a.ProcessSample(x, 0), b.ProcessSample(x, 0), 15);
        }
    }
}
