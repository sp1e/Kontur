using System;

namespace Kontur.Dsp.Measurement;

public readonly record struct ResidualStats(double RmsDb, double WorstDb, double WorstHz, double OffsetDb);

/// <summary>Compares measured + EQ against a target. A measurement is in arbitrary SPL units,
/// so the corrected response is aligned to the target by its mean over 300 Hz - 3 kHz, where headphone
/// measurements are most repeatable. Error statistics stop at 10 kHz: above that, seating and
/// ear-canal resonances move a measurement by more than any EQ should chase.</summary>
public static class Correction
{
    public const double AlignLoHz = 300.0;
    public const double AlignHiHz = 3000.0;
    public const double StatsLoHz = 20.0;
    public const double StatsHiHz = 10000.0;

    /// <summary>Offset that moves measured + EQ onto the target in the alignment band. Level is
    /// not shape: the preamp and the listener's volume knob both absorb it.</summary>
    public static double AlignmentOffset(ResponseCurve measured, Func<double, double> targetDb,
                                         Func<double, double> eqDb)
    {
        double sum = 0.0;
        int n = 0;
        for (int i = 0; i < 64; i++)
        {
            double f = AlignLoHz * Math.Pow(AlignHiHz / AlignLoHz, i / 63.0);
            double m = measured.At(f);
            double t = targetDb(f);
            if (!double.IsFinite(m) || !double.IsFinite(t)) continue;
            sum += t - (m + eqDb(f));
            n++;
        }
        return n == 0 ? 0.0 : sum / n;
    }

    /// <summary>Residual = aligned measurement + EQ - target, on a 1/24-octave grid.</summary>
    public static ResidualStats Residual(ResponseCurve measured, Func<double, double> targetDb,
                                         Func<double, double> eqDb)
    {
        double offset = AlignmentOffset(measured, targetDb, eqDb);
        double sumSq = 0.0;
        int n = 0;
        double worst = 0.0;
        double worstHz = double.NaN;
        int points = (int)Math.Round(24.0 * Math.Log2(StatsHiHz / StatsLoHz)) + 1;

        for (int i = 0; i < points; i++)
        {
            double f = StatsLoHz * Math.Pow(StatsHiHz / StatsLoHz, i / (double)(points - 1));
            double m = measured.At(f);
            double t = targetDb(f);
            if (!double.IsFinite(m) || !double.IsFinite(t)) continue;
            double r = m + offset + eqDb(f) - t;
            sumSq += r * r;
            n++;
            if (Math.Abs(r) > Math.Abs(worst))
            {
                worst = r;
                worstHz = f;
            }
        }

        double rms = n == 0 ? double.NaN : Math.Sqrt(sumSq / n);
        return new ResidualStats(rms, n == 0 ? double.NaN : worst, worstHz, offset);
    }

    /// <summary>A straight line in dB per octave through 0 dB at 1 kHz.</summary>
    public static double TiltDb(double frequencyHz, double dbPerOctave)
        => dbPerOctave * Math.Log2(frequencyHz / 1000.0);
}
