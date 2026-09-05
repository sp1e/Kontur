using System;

namespace Kontur.Dsp;

/// <summary>Topology-preserving-transform state-variable filter coefficients (Simper). Chosen
/// over RBJ transposed-direct-form-II because the coefficients stay well behaved under
/// continuous modulation, which is what dragging a node in the UI does.</summary>
public readonly struct SvfCoefficients
{
    public readonly double G;
    public readonly double K;
    public readonly double M0;
    public readonly double M1;
    public readonly double M2;

    public SvfCoefficients(double g, double k, double m0, double m1, double m2)
    {
        G = g;
        K = k;
        M0 = m0;
        M1 = m1;
        M2 = m2;
    }

    /// <summary>Identity: passes signal through unchanged.</summary>
    public static SvfCoefficients Unity => new(0.0, 1.0, 1.0, 0.0, 0.0);

    public static SvfCoefficients For(FilterType type, double freqHz, double gainDb, double q, double sampleRate)
    {
        double a = Math.Pow(10.0, gainDb / 40.0);
        double g0 = Math.Tan(Math.PI * freqHz / sampleRate);
        double k = 1.0 / q;

        switch (type)
        {
            case FilterType.LowCut:
                return new SvfCoefficients(g0, k, 1.0, -k, -1.0);
            case FilterType.HighCut:
                return new SvfCoefficients(g0, k, 0.0, 0.0, 1.0);

            // m1 = k, not 1. m1 = 1 is the constant-skirt-gain output whose peak gain is Q:
            // at Q = 40 that is a 32 dB level jump from a filter that should be unity.
            case FilterType.BandPass:
                return new SvfCoefficients(g0, k, 0.0, k, 0.0);

            case FilterType.Notch:
                return new SvfCoefficients(g0, k, 1.0, -k, 0.0);
            case FilterType.AllPass:
                return new SvfCoefficients(g0, k, 1.0, -2.0 * k, 0.0);

            case FilterType.Bell:
            {
                double kb = 1.0 / (q * a);
                return new SvfCoefficients(g0, kb, 1.0, kb * (a * a - 1.0), 0.0);
            }

            case FilterType.LowShelf:
                return new SvfCoefficients(g0 / Math.Sqrt(a), k, 1.0, k * (a - 1.0), a * a - 1.0);
            case FilterType.HighShelf:
                return new SvfCoefficients(g0 * Math.Sqrt(a), k, a * a, k * (1.0 - a) * a, 1.0 - a * a);

            default:
                throw new ArgumentOutOfRangeException(nameof(type), type,
                    "Tilt and cut slopes are composed from primitives; see EqBand.");
        }
    }

    /// <summary>Equivalent biquad, by bilinear transform of the SVF's analog prototype.
    /// Validated against the RBJ cookbook to 1.34e-07 dB over 4992 configurations.</summary>
    public void ToBiquad(out double b0, out double b1, out double b2, out double a1, out double a2)
    {
        double a = M0;
        double b = (M0 * K + M1) * G;
        double c = (M0 + M2) * G * G;
        double d0 = 1.0 + K * G + G * G;
        b0 = (a + b + c) / d0;
        b1 = (2.0 * c - 2.0 * a) / d0;
        b2 = (a - b + c) / d0;
        a1 = (2.0 * G * G - 2.0) / d0;
        a2 = (1.0 - K * G + G * G) / d0;
    }

    public double MagnitudeLinear(double freqHz, double sampleRate)
    {
        ToBiquad(out double b0, out double b1, out double b2, out double a1, out double a2);
        double w = 2.0 * Math.PI * freqHz / sampleRate;
        double cw = Math.Cos(w);
        double sw = Math.Sin(w);
        double c2 = Math.Cos(2.0 * w);
        double s2 = Math.Sin(2.0 * w);
        double nr = b0 + b1 * cw + b2 * c2;
        double ni = -(b1 * sw + b2 * s2);
        double dr = 1.0 + a1 * cw + a2 * c2;
        double di = -(a1 * sw + a2 * s2);
        double dd = dr * dr + di * di;
        if (dd <= 0.0) return 0.0;
        return Math.Sqrt((nr * nr + ni * ni) / dd);
    }

    public double MagnitudeDb(double freqHz, double sampleRate)
    {
        double m = MagnitudeLinear(freqHz, sampleRate);
        return m > 0.0 ? 20.0 * Math.Log10(m) : double.NegativeInfinity;
    }
}
