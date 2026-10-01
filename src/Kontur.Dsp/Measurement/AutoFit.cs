using System;

namespace Kontur.Dsp.Measurement;

/// <summary>Settings for <see cref="AutoFit"/>. Defaults are the spec's (section 6).</summary>
public sealed record FitOptions
{
    public int Bands { get; init; } = 8;

    /// <summary>Band 1 a low shelf, band N a high shelf. Broad tilts are what shelves are for.
    /// Applies from three bands up; below that every band is a bell.</summary>
    public bool ReserveShelves { get; init; } = true;

    public double SmoothingOctaves { get; init; } = 1.0 / 12.0;
    public double MaxGainDb { get; init; } = 12.0;
    public double MinQ { get; init; } = 0.3;
    public double MaxQ { get; init; } = 10.0;

    /// <summary>Full correction below this, none above <see cref="TaperEndHz"/>. Coupler
    /// resonances make headphone measurements unreliable up there; chasing them makes it worse.</summary>
    public double TaperStartHz { get; init; } = 8000.0;
    public double TaperEndHz { get; init; } = 16000.0;

    /// <summary>Levenberg-Marquardt iterations after each band is added.</summary>
    public int IterationsPerStage { get; init; } = 25;
}

/// <summary>The bands found, and the weighted RMS error left on the fit grid - the solver's
/// own objective, which never rises as bands are added.</summary>
public sealed record FitResult(BandParameters[] Bands, double RmsDb);

/// <summary>Fits N parametric bands so measured + EQ lands on the target (spec section 6).
///
/// Built in stages, one band at a time: each new band is seeded on the largest remaining
/// residual peak, then Levenberg-Marquardt refines every band together. A seed or step is only
/// kept if it lowers the error, so fitting N bands can never end worse than N - 1 - the
/// monotonicity the spec's solver test asks for holds by construction. Deterministic: no
/// randomness, so the same inputs always give the same bands.</summary>
public static class AutoFit
{
    public const int GridPoints = 512;
    public const double GridLoHz = 20.0;
    public const double GridHiHz = 20000.0;

    const double LowShelfHz = 105.0;
    const double HighShelfHz = 6000.0;

    public static double[] Grid()
    {
        var g = new double[GridPoints];
        for (int i = 0; i < GridPoints; i++) g[i] = GridLoHz * Math.Pow(GridHiHz / GridLoHz, i / (GridPoints - 1.0));
        return g;
    }

    /// <summary>What the EQ should do at each grid point: target minus smoothed measurement
    /// minus any EQ already fixed (the graphic bank), level-aligned over 300 Hz - 3 kHz and
    /// tapered to zero at the top. Weight is zero where the measurement says nothing.</summary>
    public static double[] Desired(ResponseCurve measured, Func<double, double> targetDb,
                                   Func<double, double>? fixedEqDb, FitOptions o, out double[] weight)
    {
        double[] grid = Grid();
        double[] smooth = Smooth(measured, grid, o.SmoothingOctaves);
        var r = new double[GridPoints];
        weight = new double[GridPoints];

        double sum = 0.0;
        int n = 0;
        for (int i = 0; i < GridPoints; i++)
        {
            double t = targetDb(grid[i]);
            double fx = fixedEqDb?.Invoke(grid[i]) ?? 0.0;
            if (!double.IsFinite(smooth[i]) || !double.IsFinite(t) || !double.IsFinite(fx))
            {
                r[i] = double.NaN;
                continue;
            }
            r[i] = t - smooth[i] - fx;
            if (grid[i] >= Correction.AlignLoHz && grid[i] <= Correction.AlignHiHz)
            {
                sum += r[i];
                n++;
            }
        }
        double offset = n == 0 ? 0.0 : sum / n;

        double lo = Math.Log(o.TaperStartHz), hi = Math.Log(o.TaperEndHz);
        for (int i = 0; i < GridPoints; i++)
        {
            if (double.IsNaN(r[i]))
            {
                r[i] = 0.0;
                continue;
            }
            double x = Math.Log(grid[i]);
            double taper = x <= lo ? 1.0 : x >= hi ? 0.0 : 0.5 + 0.5 * Math.Cos(Math.PI * (x - lo) / (hi - lo));
            r[i] = (r[i] - offset) * taper;
            weight[i] = 1.0;
        }
        return r;
    }

    public static FitResult Fit(ResponseCurve measured, Func<double, double> targetDb,
                                Func<double, double>? fixedEqDb, FitOptions o, double sampleRate)
    {
        double[] desired = Desired(measured, targetDb, fixedEqDb, o, out double[] weight);
        return FitDesired(desired, weight, o, sampleRate);
    }

    /// <summary>The solver proper, on a desired curve already on <see cref="Grid"/>.</summary>
    public static FitResult FitDesired(double[] desired, double[] weight, FitOptions o, double sampleRate)
    {
        int total = Math.Clamp(o.Bands, 1, EqEngine.MaxBands);
        var model = new Model(desired, weight, o, sampleRate);

        if (o.ReserveShelves && total >= 3)
        {
            model.Add(FilterType.LowShelf, LowShelfHz, MeanOver(desired, weight, GridLoHz, 80.0), 0.707);
            model.Add(FilterType.HighShelf, HighShelfHz, MeanOver(desired, weight, 3000.0, o.TaperStartHz), 0.707);
            model.Refine(o.IterationsPerStage);
        }

        while (model.Count < total)
        {
            model.SeedBell();
            model.Refine(o.IterationsPerStage);
        }

        return new FitResult(model.Bands(), Math.Sqrt(model.Cost / Math.Max(1.0, model.WeightSum)));
    }

    static double MeanOver(double[] desired, double[] weight, double loHz, double hiHz)
    {
        double[] grid = Grid();
        double s = 0.0, w = 0.0;
        for (int i = 0; i < GridPoints; i++)
        {
            if (grid[i] < loHz || grid[i] > hiHz) continue;
            s += desired[i] * weight[i];
            w += weight[i];
        }
        return w == 0.0 ? 0.0 : s / w;
    }

    /// <summary>Box smoothing over a fraction of an octave, in dB, skipping unmeasured points.</summary>
    static double[] Smooth(ResponseCurve measured, double[] grid, double octaves)
    {
        var raw = new double[grid.Length];
        for (int i = 0; i < grid.Length; i++) raw[i] = measured.At(grid[i]);
        if (octaves <= 0.0) return raw;

        double perOctave = (grid.Length - 1) / Math.Log2(grid[^1] / grid[0]);
        int half = Math.Max(0, (int)Math.Round(octaves * perOctave / 2.0));
        var smooth = new double[grid.Length];
        for (int i = 0; i < grid.Length; i++)
        {
            if (!double.IsFinite(raw[i]))
            {
                smooth[i] = double.NaN;
                continue;
            }
            double s = 0.0;
            int n = 0;
            for (int j = Math.Max(0, i - half); j <= Math.Min(grid.Length - 1, i + half); j++)
            {
                if (!double.IsFinite(raw[j])) continue;
                s += raw[j];
                n++;
            }
            smooth[i] = s / n;
        }
        return smooth;
    }

    /// <summary>Bands as (log f, gain, log Q) with their responses cached on the grid.</summary>
    sealed class Model
    {
        readonly double[] _desired;
        readonly double[] _weight;
        readonly double[] _grid = Grid();
        readonly FitOptions _o;
        readonly double _fs;
        readonly FilterType[] _type = new FilterType[EqEngine.MaxBands];
        readonly double[] _p = new double[3 * EqEngine.MaxBands];
        readonly double[][] _resp = new double[EqEngine.MaxBands][];
        readonly double[] _sum = new double[GridPoints];

        public Model(double[] desired, double[] weight, FitOptions o, double fs)
        {
            _desired = desired;
            _weight = weight;
            _o = o;
            _fs = fs;
            foreach (double w in weight) WeightSum += w;
            Cost = CostOf(_sum);
        }

        public int Count { get; private set; }
        public double Cost { get; private set; }
        public double WeightSum { get; }

        public void Add(FilterType type, double hz, double gainDb, double q)
        {
            int j = Count++;
            _type[j] = type;
            _p[3 * j] = Math.Log(hz);
            _p[3 * j + 1] = gainDb;
            _p[3 * j + 2] = Math.Log(q);
            Project(_p, j);
            _resp[j] = Response(j, _p);
            for (int i = 0; i < GridPoints; i++) _sum[i] += _resp[j][i];
            Cost = CostOf(_sum);
        }

        /// <summary>A bell on the largest weighted residual, its Q from the half-height width.
        /// Kept only if it helps; otherwise it starts at 0 dB and costs nothing.</summary>
        public void SeedBell()
        {
            int peak = -1;
            double best = 0.0;
            for (int i = 0; i < GridPoints; i++)
            {
                double e = (_desired[i] - _sum[i]) * _weight[i];
                if (Math.Abs(e) > best)
                {
                    best = Math.Abs(e);
                    peak = i;
                }
            }

            if (peak < 0)
            {
                Add(FilterType.Bell, 1000.0, 0.0, 1.0);
                return;
            }

            double g = _desired[peak] - _sum[peak];
            int lo = peak, hi = peak;
            while (lo > 0 && Math.Sign(_desired[lo - 1] - _sum[lo - 1]) == Math.Sign(g)
                   && Math.Abs(_desired[lo - 1] - _sum[lo - 1]) > Math.Abs(g) / 2.0) lo--;
            while (hi < GridPoints - 1 && Math.Sign(_desired[hi + 1] - _sum[hi + 1]) == Math.Sign(g)
                   && Math.Abs(_desired[hi + 1] - _sum[hi + 1]) > Math.Abs(g) / 2.0) hi++;
            double bw = Math.Max(0.1, Math.Log2(_grid[hi] / _grid[lo]));
            double q = Math.Sqrt(Math.Pow(2.0, bw)) / (Math.Pow(2.0, bw) - 1.0);

            double before = Cost;
            Add(FilterType.Bell, _grid[peak], g, q);
            if (Cost < before) return;

            // Overlap with existing bands made the full-height seed worse; try half, then none.
            int j = Count - 1;
            var half = (double[])_p.Clone();
            half[3 * j + 1] = g * 0.5;
            if (TryAccept(half, before)) return;
            var none = (double[])_p.Clone();
            none[3 * j + 1] = 0.0;
            TryAccept(none, double.PositiveInfinity);
        }

        public void Refine(int iterations)
        {
            int n = 3 * Count;
            double lambda = 1e-2;
            var jac = new double[n][];
            var resid = new double[GridPoints];

            for (int it = 0; it < iterations; it++)
            {
                for (int i = 0; i < GridPoints; i++) resid[i] = _desired[i] - _sum[i];

                for (int k = 0; k < n; k++)
                {
                    int j = k / 3;
                    double h = k % 3 == 1 ? 1e-3 : 1e-4;
                    var trial = (double[])_p.Clone();
                    trial[k] += h;
                    double[] r = Response(j, trial);
                    var col = jac[k] ??= new double[GridPoints];
                    for (int i = 0; i < GridPoints; i++) col[i] = (r[i] - _resp[j][i]) / h;
                }

                var a = new double[n, n];
                var b = new double[n];
                for (int x = 0; x < n; x++)
                {
                    for (int i = 0; i < GridPoints; i++) b[x] += jac[x][i] * _weight[i] * resid[i];
                    for (int y = x; y < n; y++)
                    {
                        double s = 0.0;
                        for (int i = 0; i < GridPoints; i++) s += jac[x][i] * _weight[i] * jac[y][i];
                        a[x, y] = s;
                        a[y, x] = s;
                    }
                }

                bool improved = false;
                for (int attempt = 0; attempt < 10 && !improved; attempt++)
                {
                    var m = (double[,])a.Clone();
                    for (int x = 0; x < n; x++) m[x, x] += lambda * (a[x, x] + 1e-9);
                    double[]? step = Solve(m, (double[])b.Clone());
                    if (step is null)
                    {
                        lambda *= 4.0;
                        continue;
                    }

                    var trial = (double[])_p.Clone();
                    for (int k = 0; k < n; k++) trial[k] += step[k];
                    double before = Cost;
                    if (TryAccept(trial, before))
                    {
                        improved = true;
                        lambda = Math.Max(1e-7, lambda / 3.0);
                        if (before - Cost < 1e-9 * Math.Max(1.0, before)) return;
                    }
                    else
                    {
                        lambda *= 4.0;
                    }
                }
                if (!improved) return;
            }
        }

        /// <summary>Takes the trial parameters if they lower the cost.</summary>
        bool TryAccept(double[] trial, double before)
        {
            for (int j = 0; j < Count; j++) Project(trial, j);
            var responses = new double[Count][];
            var sum = new double[GridPoints];
            for (int j = 0; j < Count; j++)
            {
                responses[j] = Response(j, trial);
                for (int i = 0; i < GridPoints; i++) sum[i] += responses[j][i];
            }
            double cost = CostOf(sum);
            if (!(cost < before)) return false;

            Array.Copy(trial, _p, 3 * Count);
            for (int j = 0; j < Count; j++) _resp[j] = responses[j];
            Array.Copy(sum, _sum, GridPoints);
            Cost = cost;
            return true;
        }

        void Project(double[] p, int j)
        {
            double fLo = GridLoHz, fHi = GridHiHz, qLo = _o.MinQ, qHi = _o.MaxQ;
            if (_type[j] == FilterType.LowShelf) { fHi = 1000.0; qLo = 0.4; qHi = 1.0; }
            if (_type[j] == FilterType.HighShelf) { fLo = 1000.0; fHi = _o.TaperEndHz; qLo = 0.4; qHi = 1.0; }
            p[3 * j] = Math.Clamp(p[3 * j], Math.Log(fLo), Math.Log(fHi));
            p[3 * j + 1] = Math.Clamp(p[3 * j + 1], -_o.MaxGainDb, _o.MaxGainDb);
            p[3 * j + 2] = Math.Clamp(p[3 * j + 2], Math.Log(qLo), Math.Log(qHi));
        }

        double[] Response(int j, double[] p)
        {
            var c = SvfCoefficients.For(_type[j], Math.Exp(p[3 * j]), p[3 * j + 1], Math.Exp(p[3 * j + 2]), _fs);
            var r = new double[GridPoints];
            for (int i = 0; i < GridPoints; i++) r[i] = c.MagnitudeDb(_grid[i], _fs);
            return r;
        }

        double CostOf(double[] sum)
        {
            double c = 0.0;
            for (int i = 0; i < GridPoints; i++)
            {
                double e = _desired[i] - sum[i];
                c += _weight[i] * e * e;
            }
            return c;
        }

        public BandParameters[] Bands()
        {
            var bands = new BandParameters[Count];
            for (int j = 0; j < Count; j++)
            {
                bands[j] = BandParameters.Default() with
                {
                    Type = _type[j],
                    FrequencyHz = Math.Round(Math.Exp(_p[3 * j]), 1),
                    GainDb = Math.Round(_p[3 * j + 1], 2),
                    Q = Math.Round(Math.Exp(_p[3 * j + 2]), 3),
                };
            }
            // Shelves keep slots 1 and N as the spec reserves them; bells sit between, by frequency.
            static int Rank(FilterType t) => t == FilterType.LowShelf ? 0 : t == FilterType.HighShelf ? 2 : 1;
            Array.Sort(bands, (x, y) => Rank(x.Type) != Rank(y.Type)
                ? Rank(x.Type).CompareTo(Rank(y.Type))
                : x.FrequencyHz.CompareTo(y.FrequencyHz));
            return bands;
        }

        /// <summary>Gaussian elimination with partial pivoting; null if singular.</summary>
        static double[]? Solve(double[,] a, double[] b)
        {
            int n = b.Length;
            for (int c = 0; c < n; c++)
            {
                int piv = c;
                for (int r = c + 1; r < n; r++) if (Math.Abs(a[r, c]) > Math.Abs(a[piv, c])) piv = r;
                if (Math.Abs(a[piv, c]) < 1e-14) return null;
                if (piv != c)
                {
                    for (int k = 0; k < n; k++) (a[c, k], a[piv, k]) = (a[piv, k], a[c, k]);
                    (b[c], b[piv]) = (b[piv], b[c]);
                }
                for (int r = c + 1; r < n; r++)
                {
                    double f = a[r, c] / a[c, c];
                    if (f == 0.0) continue;
                    for (int k = c; k < n; k++) a[r, k] -= f * a[c, k];
                    b[r] -= f * b[c];
                }
            }
            var x = new double[n];
            for (int r = n - 1; r >= 0; r--)
            {
                double s = b[r];
                for (int k = r + 1; k < n; k++) s -= a[r, k] * x[k];
                x[r] = s / a[r, r];
            }
            return x;
        }
    }
}
