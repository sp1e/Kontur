using System;
using Kontur.Dsp;
using Kontur.Dsp.Measurement;
using Xunit;

namespace Kontur.Dsp.Tests;

/// <summary>The inputs here are synthetic and labelled as such. They test the parsers, not any
/// headphone; no real measurement is embedded in this repository.</summary>
public class MeasurementTests
{
    [Fact]
    public void AutoEqCsv_ReadsTheRawColumn()
    {
        const string csv = "frequency,raw,error,smoothed\n20.0,3.0,1.0,2.5\n1000.0,0.0,0.0,0.0\n20000.0,-6.0,0.0,-5.0\n";
        var m = MeasurementParser.Parse(csv);
        Assert.Equal("AutoEq CSV", m.Format);
        Assert.Equal(3, m.Points);
        Assert.Equal(3.0, m.Curve.At(20.0), 9);
        Assert.Equal(-6.0, m.Curve.At(20000.0), 9);
    }

    [Fact]
    public void RewExport_SkipsCommentsAndPhase()
    {
        const string txt = "* Measurement data measured by REW\n* Freq(Hz) SPL(dB) Phase(degrees)\n20.000 80.5 -12.0\n1000.000 75.0 3.0\n20000.000 70.0 9.0\n";
        var m = MeasurementParser.Parse(txt);
        Assert.Equal("REW export", m.Format);
        Assert.Equal(75.0, m.Curve.At(1000.0), 9);
    }

    [Fact]
    public void SwedishLocale_SemicolonAndDecimalComma()
    {
        var m = MeasurementParser.Parse("Hz;dB\n20,5;-3,25\n1000;0\n");
        Assert.Equal(-3.25, m.Curve.At(20.5), 9);
    }

    [Fact]
    public void DecimalCommaWithSpaceSeparator()
    {
        var m = MeasurementParser.Parse("20,5 -3,25\n1000 0\n");
        Assert.Equal(-3.25, m.Curve.At(20.5), 9);
    }

    [Fact]
    public void Garbage_IsRejectedNotGuessed()
    {
        Assert.Throws<FormatException>(() => MeasurementParser.Parse("hello\nworld\n"));
        Assert.Throws<FormatException>(() => MeasurementParser.Parse("1000 0\n"));
    }

    [Fact]
    public void Curve_InterpolatesInLogFrequencyAndGapsOutsideSpan()
    {
        var c = new ResponseCurve(new[] { 100.0, 1000.0, 10.0 }, new[] { 0.0, 10.0, -5.0 });
        Assert.Equal(-5.0, c.At(10.0), 9);
        // sqrt(100*1000) is the log midpoint between the 100 and 1000 Hz points.
        Assert.Equal(5.0, c.At(Math.Sqrt(100.0 * 1000.0)), 9);
        Assert.True(double.IsNaN(c.At(5.0)));
        Assert.True(double.IsNaN(c.At(2000.0)));
    }

    [Fact]
    public void Preset_ReadsEqualizerApoLines()
    {
        const string txt = "Preamp: -6.2 dB\nFilter 1: ON LSC Fc 105 Hz Gain 5.5 dB Q 0.70\nFilter 2: ON PK Fc 2000 Hz Gain -3.2 dB Q 1.41\nFilter 3: OFF HSC Fc 10000 Hz Gain -2 dB Q 0.7\nFilter 4: ON XX Fc 10 Hz\n";
        var p = PresetParser.Parse(txt);
        Assert.Equal(-6.2, p.PreampDb, 9);
        Assert.Equal(3, p.Bands.Count);
        Assert.Equal(1, p.Skipped);
        Assert.Equal(FilterType.LowShelf, p.Bands[0].Type);
        Assert.Equal(105.0, p.Bands[0].FrequencyHz, 9);
        Assert.Equal(FilterType.Bell, p.Bands[1].Type);
        Assert.Equal(-3.2, p.Bands[1].GainDb, 9);
        Assert.Equal(1.41, p.Bands[1].Q, 9);
        Assert.False(p.Bands[2].Enabled);
    }

    [Fact]
    public void Residual_IsZeroWhenEqCancelsTheDeviation()
    {
        // Synthetic: a measurement with a +6 dB bump at 100 Hz on an 80 dB plateau.
        var f = new double[200];
        var d = new double[200];
        var bump = new EqEngine { SampleRate = 48000.0, BandCount = 1 };
        bump.SetBand(0, BandParameters.Default(100.0) with { GainDb = 6.0, Q = 1.0 });
        for (int i = 0; i < 200; i++)
        {
            f[i] = 20.0 * Math.Pow(1000.0, i / 199.0);
            d[i] = 80.0 + bump.MagnitudeDb(f[i]);
        }
        var measured = new ResponseCurve(f, d);

        var eq = new EqEngine { SampleRate = 48000.0, BandCount = 1 };
        eq.SetBand(0, BandParameters.Default(100.0) with { GainDb = -6.0, Q = 1.0 });

        var none = Correction.Residual(measured, _ => 0.0, _ => 0.0);
        var fixedUp = Correction.Residual(measured, _ => 0.0, eq.MagnitudeDb);

        Assert.InRange(none.WorstDb, 5.0, 6.1);
        Assert.InRange(fixedUp.OffsetDb, -80.01, -79.99);
        Assert.InRange(fixedUp.RmsDb, 0.0, 0.05);
        Assert.InRange(none.OffsetDb, -81.0, -80.0);
    }

    [Fact]
    public void Tilt_IsZeroAtOneKilohertz()
    {
        Assert.Equal(0.0, Correction.TiltDb(1000.0, -1.0), 12);
        Assert.Equal(-1.0, Correction.TiltDb(2000.0, -1.0), 12);
    }
}
