using System;

namespace Kontur.Dsp;

/// <summary>Fixed band layouts for the graphic screen. Filters sit on the exact base-2 series
/// (1 kHz times 2^(k*step)); the nominal ISO 266 values are labels only. A 1/3-octave bank
/// tuned to the rounded labels would put 31.5 Hz where 31.25 Hz belongs, and the error
/// compounds when faders overlap.</summary>
public static class GraphicBands
{
    public static readonly int[] Resolutions = { 10, 15, 20, 31 };

    /// <summary>Fader travel. Wider than this and a graphic bank stops being a graphic EQ and
    /// becomes a badly controlled parametric one.</summary>
    public const double RangeDb = 12.0;

    static readonly string[] Octave =
        { "31.5", "63", "125", "250", "500", "1k", "2k", "4k", "8k", "16k" };

    static readonly string[] TwoThirds =
        { "25", "40", "63", "100", "160", "250", "400", "630", "1k", "1.6k", "2.5k", "4k", "6.3k", "10k", "16k" };

    static readonly string[] Half =
        { "31.5", "45", "63", "90", "125", "180", "250", "355", "500", "710", "1k", "1.4k", "2k",
          "2.8k", "4k", "5.6k", "8k", "11k", "16k", "22k" };

    static readonly string[] Third =
        { "20", "25", "31.5", "40", "50", "63", "80", "100", "125", "160", "200", "250", "315", "400",
          "500", "630", "800", "1k", "1.25k", "1.6k", "2k", "2.5k", "3.15k", "4k", "5k", "6.3k", "8k",
          "10k", "12.5k", "16k", "20k" };

    public static bool IsValid(int resolution) => Array.IndexOf(Resolutions, resolution) >= 0;

    /// <summary>Bandwidth of one fader in octaves.</summary>
    public static double BandwidthOctaves(int resolution) => resolution switch
    {
        10 => 1.0,
        15 => 2.0 / 3.0,
        20 => 0.5,
        _ => 1.0 / 3.0,
    };

    /// <summary>Constant-Q bell whose -3 dB points span one fader's bandwidth:
    /// Q = 2^(N/2) / (2^N - 1).</summary>
    public static double Q(int resolution)
    {
        double n = BandwidthOctaves(resolution);
        return Math.Pow(2.0, n / 2.0) / (Math.Pow(2.0, n) - 1.0);
    }

    public static string[] Labels(int resolution) => resolution switch
    {
        10 => Octave,
        15 => TwoThirds,
        20 => Half,
        _ => Third,
    };

    public static double[] Frequencies(int resolution)
    {
        double step = BandwidthOctaves(resolution);
        int first = resolution switch
        {
            10 => -5,   // 31.25 Hz
            15 => -8,   // 25 Hz in 2/3-octave steps
            20 => -10,  // 31.25 Hz in half-octave steps
            _ => -17,   // 20 Hz in third-octave steps
        };
        var f = new double[resolution];
        for (int i = 0; i < resolution; i++)
        {
            f[i] = 1000.0 * Math.Pow(2.0, (first + i) * step);
        }
        return f;
    }

    /// <summary>The band a fader drives. Bell, stereo, constant Q.</summary>
    public static BandParameters Band(int resolution, int index, double gainDb)
    {
        double g = gainDb < -RangeDb ? -RangeDb : (gainDb > RangeDb ? RangeDb : gainDb);
        return BandParameters.Default(Frequencies(resolution)[index]) with
        {
            GainDb = g,
            Q = Q(resolution),
        };
    }
}
