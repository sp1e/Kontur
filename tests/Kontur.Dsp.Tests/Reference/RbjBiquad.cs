using System;
using Kontur.Dsp;

namespace Kontur.Dsp.Tests.Reference;

public readonly record struct Biquad(double B0, double B1, double B2, double A1, double A2);

/// <summary>Audio EQ Cookbook (Robert Bristow-Johnson) biquads, normalised by a0. This is the
/// independent oracle: it shares no code with the SVF under test.</summary>
public static class RbjBiquad
{
    public static Biquad For(FilterType type, double f0, double gainDb, double q, double fs)
    {
        double a = Math.Pow(10.0, gainDb / 40.0);
        double w = 2.0 * Math.PI * f0 / fs;
        double c = Math.Cos(w);
        double alpha = Math.Sin(w) / (2.0 * q);
        double b0, b1, b2, a0, a1, a2;

        switch (type)
        {
            case FilterType.HighCut:
                b0 = (1 - c) / 2; b1 = 1 - c; b2 = (1 - c) / 2;
                a0 = 1 + alpha; a1 = -2 * c; a2 = 1 - alpha; break;
            case FilterType.LowCut:
                b0 = (1 + c) / 2; b1 = -(1 + c); b2 = (1 + c) / 2;
                a0 = 1 + alpha; a1 = -2 * c; a2 = 1 - alpha; break;
            case FilterType.BandPass:
                b0 = alpha; b1 = 0.0; b2 = -alpha;
                a0 = 1 + alpha; a1 = -2 * c; a2 = 1 - alpha; break;
            case FilterType.Notch:
                b0 = 1.0; b1 = -2 * c; b2 = 1.0;
                a0 = 1 + alpha; a1 = -2 * c; a2 = 1 - alpha; break;
            case FilterType.AllPass:
                b0 = 1 - alpha; b1 = -2 * c; b2 = 1 + alpha;
                a0 = 1 + alpha; a1 = -2 * c; a2 = 1 - alpha; break;
            case FilterType.Bell:
                b0 = 1 + alpha * a; b1 = -2 * c; b2 = 1 - alpha * a;
                a0 = 1 + alpha / a; a1 = -2 * c; a2 = 1 - alpha / a; break;
            case FilterType.LowShelf:
            {
                double sa = 2.0 * Math.Sqrt(a) * alpha;
                b0 = a * ((a + 1) - (a - 1) * c + sa);
                b1 = 2 * a * ((a - 1) - (a + 1) * c);
                b2 = a * ((a + 1) - (a - 1) * c - sa);
                a0 = (a + 1) + (a - 1) * c + sa;
                a1 = -2 * ((a - 1) + (a + 1) * c);
                a2 = (a + 1) + (a - 1) * c - sa; break;
            }
            case FilterType.HighShelf:
            {
                double sa = 2.0 * Math.Sqrt(a) * alpha;
                b0 = a * ((a + 1) + (a - 1) * c + sa);
                b1 = -2 * a * ((a - 1) + (a + 1) * c);
                b2 = a * ((a + 1) + (a - 1) * c - sa);
                a0 = (a + 1) - (a - 1) * c + sa;
                a1 = 2 * ((a - 1) - (a + 1) * c);
                a2 = (a + 1) - (a - 1) * c - sa; break;
            }
            default:
                throw new ArgumentOutOfRangeException(nameof(type), type,
                    "Tilt is composed from two shelves and has no single RBJ form.");
        }
        return new Biquad(b0 / a0, b1 / a0, b2 / a0, a1 / a0, a2 / a0);
    }
}
