using System;

namespace Kontur.Dsp.Tests.Reference;

public static class BiquadResponse
{
    /// <summary>Below this linear magnitude a dB comparison is meaningless: notch centres and
    /// bandpass nulls are infinitely deep, so any difference there is a floating-point
    /// artefact.</summary>
    public const double NullFloorLinear = 1e-4;

    public static double MagnitudeLinear(in Biquad q, double f, double fs)
    {
        double w = 2.0 * Math.PI * f / fs;
        double cw = Math.Cos(w);
        double sw = Math.Sin(w);
        double c2 = Math.Cos(2.0 * w);
        double s2 = Math.Sin(2.0 * w);
        double nr = q.B0 + q.B1 * cw + q.B2 * c2;
        double ni = -(q.B1 * sw + q.B2 * s2);
        double dr = 1.0 + q.A1 * cw + q.A2 * c2;
        double di = -(q.A1 * sw + q.A2 * s2);
        double dd = dr * dr + di * di;
        if (dd <= 0.0) return 0.0;
        return Math.Sqrt((nr * nr + ni * ni) / dd);
    }

    public static double MagnitudeDb(in Biquad q, double f, double fs)
    {
        double m = MagnitudeLinear(q, f, fs);
        return m > 0.0 ? 20.0 * Math.Log10(m) : double.NegativeInfinity;
    }
}
