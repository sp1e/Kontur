using System;
using System.Collections.Generic;

namespace Kontur.Dsp.Measurement;

/// <summary>A measured or target response: frequency/level pairs, sorted ascending.
/// Interpolates linearly in log-frequency, which is how every measurement rig spaces its
/// points. Outside the measured span it returns NaN rather than extrapolating - a curve that
/// was never measured below 20 Hz has no value there, and the plot leaves a gap.</summary>
public sealed class ResponseCurve
{
    readonly double[] _logF;
    readonly double[] _db;

    public ResponseCurve(IReadOnlyList<double> frequencies, IReadOnlyList<double> levels)
    {
        if (frequencies.Count != levels.Count)
            throw new ArgumentException("frequency and level counts differ");

        var pairs = new List<(double F, double Db)>(frequencies.Count);
        for (int i = 0; i < frequencies.Count; i++)
        {
            double f = frequencies[i];
            double d = levels[i];
            if (f > 0.0 && double.IsFinite(f) && double.IsFinite(d)) pairs.Add((f, d));
        }
        pairs.Sort((a, b) => a.F.CompareTo(b.F));

        // Drop duplicate frequencies; keep the first.
        var logF = new List<double>(pairs.Count);
        var db = new List<double>(pairs.Count);
        double last = double.NaN;
        foreach (var (f, d) in pairs)
        {
            if (f == last) continue;
            logF.Add(Math.Log(f));
            db.Add(d);
            last = f;
        }
        if (logF.Count < 2) throw new FormatException("a response needs at least two points");

        _logF = logF.ToArray();
        _db = db.ToArray();
    }

    public int Count => _db.Length;

    public double MinFrequency => Math.Exp(_logF[0]);

    public double MaxFrequency => Math.Exp(_logF[^1]);

    public double At(double frequencyHz)
    {
        if (!(frequencyHz > 0.0)) return double.NaN;
        double x = Math.Log(frequencyHz);
        if (x < _logF[0] - 1e-9 || x > _logF[^1] + 1e-9) return double.NaN;
        int i = Array.BinarySearch(_logF, x);
        if (i >= 0) return _db[i];
        int hi = ~i;
        if (hi <= 0) return _db[0];
        if (hi >= _logF.Length) return _db[^1];
        int lo = hi - 1;
        double t = (x - _logF[lo]) / (_logF[hi] - _logF[lo]);
        return _db[lo] + t * (_db[hi] - _db[lo]);
    }

    /// <summary>Mean level over a band, sampled on a log grid. NaN if the band lies outside
    /// the measured span.</summary>
    public double MeanDb(double loHz, double hiHz, int points = 64)
    {
        double sum = 0.0;
        int n = 0;
        for (int i = 0; i < points; i++)
        {
            double f = loHz * Math.Pow(hiHz / loHz, i / (double)(points - 1));
            double v = At(f);
            if (double.IsFinite(v)) { sum += v; n++; }
        }
        return n == 0 ? double.NaN : sum / n;
    }
}
