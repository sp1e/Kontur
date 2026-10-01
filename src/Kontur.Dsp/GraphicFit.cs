using System;

namespace Kontur.Dsp;

/// <summary>Sets graphic fader gains so the bank reproduces a target curve at the band
/// centres. Adjacent constant-Q bells overlap, so a fader set to the target value overshoots;
/// a damped fixed-point iteration on the measured composite removes the overlap.</summary>
public static class GraphicFit
{
    public static double[] Match(Func<double, double> targetDb, int resolution, double sampleRate,
                                 int iterations = 60)
    {
        double[] f = GraphicBands.Frequencies(resolution);
        var gains = new double[resolution];
        var bank = new EqEngine(resolution) { SampleRate = sampleRate, BandCount = resolution };

        var target = new double[resolution];
        for (int i = 0; i < resolution; i++)
        {
            double t = targetDb(f[i]);
            target[i] = double.IsFinite(t) ? t : 0.0;
            gains[i] = target[i];
        }

        for (int it = 0; it < iterations; it++)
        {
            for (int i = 0; i < resolution; i++)
            {
                bank.SetBand(i, GraphicBands.Band(resolution, i, gains[i]));
            }
            for (int i = 0; i < resolution; i++)
            {
                double err = target[i] - bank.MagnitudeDb(f[i]);
                double g = gains[i] + 0.5 * err;
                gains[i] = Math.Clamp(g, -GraphicBands.RangeDb, GraphicBands.RangeDb);
            }
        }

        for (int i = 0; i < resolution; i++)
        {
            gains[i] = Math.Round(gains[i], 1);
        }
        return gains;
    }
}
