using System;

namespace Kontur.Dsp;

/// <summary>Sets graphic fader gains so the bank reproduces a target curve. Matching only at
/// the band centres leaves ripple between them, because adjacent constant-Q bells overlap; this
/// fits on a dense grid instead. Each iteration moves every fader by the error under its own
/// bell, weighted by that bell's shape - a damped least-squares step that converges without
/// a matrix solve and never leaves the fader range.</summary>
public static class GraphicFit
{
    const int PointsPerBand = 8;

    public static double[] Match(Func<double, double> targetDb, int resolution, double sampleRate,
                                 int iterations = 200)
    {
        double[] centres = GraphicBands.Frequencies(resolution);
        double lo = centres[0] / Math.Pow(2.0, GraphicBands.BandwidthOctaves(resolution));
        double hi = Math.Min(centres[^1] * Math.Pow(2.0, GraphicBands.BandwidthOctaves(resolution)), sampleRate * 0.45);
        int n = resolution * PointsPerBand;

        var grid = new double[n];
        var target = new double[n];
        for (int i = 0; i < n; i++)
        {
            grid[i] = lo * Math.Pow(hi / lo, i / (double)(n - 1));
            double t = targetDb(grid[i]);
            target[i] = double.IsFinite(t) ? t : 0.0;
        }

        // weight[j][i]: band j's own response at grid point i, per dB of fader gain.
        var weight = new double[resolution][];
        var weightSum = new double[resolution];
        var probe = new EqEngine(1) { SampleRate = sampleRate, BandCount = 1 };
        for (int j = 0; j < resolution; j++)
        {
            probe.SetBand(0, GraphicBands.Band(resolution, j, 6.0));
            weight[j] = new double[n];
            for (int i = 0; i < n; i++)
            {
                double w = probe.MagnitudeDb(grid[i]) / 6.0;
                weight[j][i] = w;
                weightSum[j] += w * w;
            }
        }

        var gains = new double[resolution];
        for (int j = 0; j < resolution; j++)
        {
            double t = targetDb(centres[j]);
            gains[j] = double.IsFinite(t) ? Math.Clamp(t, -GraphicBands.RangeDb, GraphicBands.RangeDb) : 0.0;
        }

        var bank = new EqEngine(resolution) { SampleRate = sampleRate, BandCount = resolution };
        var err = new double[n];
        for (int it = 0; it < iterations; it++)
        {
            for (int j = 0; j < resolution; j++) bank.SetBand(j, GraphicBands.Band(resolution, j, gains[j]));
            for (int i = 0; i < n; i++) err[i] = target[i] - bank.MagnitudeDb(grid[i]);

            for (int j = 0; j < resolution; j++)
            {
                double num = 0.0;
                for (int i = 0; i < n; i++) num += weight[j][i] * err[i];
                double step = 0.5 * num / weightSum[j];
                gains[j] = Math.Clamp(gains[j] + step, -GraphicBands.RangeDb, GraphicBands.RangeDb);
            }
        }

        for (int j = 0; j < resolution; j++) gains[j] = Math.Round(gains[j], 1);
        return gains;
    }
}
