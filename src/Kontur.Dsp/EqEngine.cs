using System;

namespace Kontur.Dsp;

/// <summary>The band list and the process path. Solo is global: if any band is soloed, only
/// soloed bands are audible.
///
/// With <see cref="Smoothing"/> on (the audio path), a parameter change is a target, not a jump:
/// frequency, gain and Q glide with a one-pole at <see cref="SmoothingTimeMs"/>, coefficients are
/// recomputed every <see cref="SmoothingBlock"/> samples, the preamp glides per sample, and
/// bypass crossfades over <see cref="BypassFadeMs"/>. Type, slope, routing, enable and solo
/// still switch at once. With it off (curve engines, tests) every change is immediate, so the
/// plotted response is always the target's.</summary>
public sealed class EqEngine
{
    /// <summary>The parametric limit. A graphic bank is the one caller that asks for more
    /// (31 ISO bands), through the capacity constructor.</summary>
    public const int MaxBands = 20;

    public const double SmoothingTimeMs = 20.0;
    public const int SmoothingBlock = 64;
    public const double BypassFadeMs = 5.0;

    private readonly EqBand[] _bands;
    private readonly BandParameters[] _params;
    private readonly BandParameters[] _current;
    private double _sampleRate = 48000.0;
    private int _bandCount;
    private double _preampTarget = 1.0;
    private double _preampGain = 1.0;
    private bool _bypassed;
    private double _wet = 1.0;
    private double _blockAlpha;
    private double _sampleAlpha;
    private double _wetStep;
    private int _phase;

    public EqEngine() : this(MaxBands)
    {
    }

    public EqEngine(int capacity)
    {
        Capacity = capacity < 1 ? 1 : capacity;
        _bands = new EqBand[Capacity];
        _params = new BandParameters[Capacity];
        _current = new BandParameters[Capacity];
        for (int i = 0; i < Capacity; i++)
        {
            _bands[i] = new EqBand();
            _params[i] = BandParameters.Default();
            _current[i] = _params[i];
            _bands[i].SetParameters(in _params[i], _sampleRate);
        }
        UpdateRates();
    }

    /// <summary>Glide parameter changes instead of applying them at once. For an engine that
    /// processes audio; leave off for one that only answers MagnitudeDb.</summary>
    public bool Smoothing { get; set; }

    public int Capacity { get; }

    public double SampleRate
    {
        get => _sampleRate;
        set
        {
            _sampleRate = value;
            for (int i = 0; i < Capacity; i++)
            {
                _params[i] = _params[i].Clamped(_sampleRate);
                _current[i] = _params[i];
                _bands[i].SetParameters(in _params[i], _sampleRate);
            }
            _preampGain = _preampTarget;
            _wet = _bypassed ? 0.0 : 1.0;
            UpdateRates();
        }
    }

    private void UpdateRates()
    {
        double tau = SmoothingTimeMs * 0.001 * _sampleRate;
        _blockAlpha = 1.0 - Math.Exp(-SmoothingBlock / tau);
        _sampleAlpha = 1.0 - Math.Exp(-1.0 / tau);
        _wetStep = 1.0 / Math.Max(1.0, BypassFadeMs * 0.001 * _sampleRate);
    }

    public int BandCount
    {
        get => _bandCount;
        set => _bandCount = value < 0 ? 0 : (value > Capacity ? Capacity : value);
    }

    public double PreampDb
    {
        get => 20.0 * Math.Log10(_preampTarget);
        set
        {
            _preampTarget = Math.Pow(10.0, value / 20.0);
            if (!Smoothing) _preampGain = _preampTarget;
        }
    }

    public bool Bypassed
    {
        get => _bypassed;
        set
        {
            _bypassed = value;
            if (!Smoothing) _wet = value ? 0.0 : 1.0;
        }
    }

    /// <summary>A band that is not yet in the active range has nothing audible to glide from,
    /// so it takes its parameters at once.</summary>
    public void SetBand(int index, in BandParameters p)
    {
        if (index < 0 || index >= Capacity) return;
        _params[index] = p.Clamped(_sampleRate);
        if (Smoothing && index < _bandCount) return;
        _current[index] = _params[index];
        _bands[index].SetParameters(in _params[index], _sampleRate);
    }

    public BandParameters GetBand(int index)
        => index < 0 || index >= Capacity ? BandParameters.Default() : _params[index];

    public void Reset()
    {
        for (int i = 0; i < Capacity; i++) _bands[i].Reset();
    }

    private bool AnySoloed()
    {
        for (int i = 0; i < _bandCount; i++)
        {
            if (_params[i].Soloed && _params[i].Enabled && !_params[i].Bypassed) return true;
        }
        return false;
    }

    private bool Audible(int i, bool soloing) => _bands[i].IsActive && (!soloing || _params[i].Soloed);

    public void ProcessBlock(Span<double> left, Span<double> right)
    {
        int n = left.Length < right.Length ? left.Length : right.Length;
        if (!Smoothing)
        {
            if (_bypassed) return;
            Run(left, right, 0, n, smoothing: false);
            return;
        }

        // Fully bypassed and staying so: bit-identical, and the bands do not run.
        if (_bypassed && _wet <= 0.0) return;
        if (!_bypassed && _wet <= 0.0)
        {
            // Coming back from bypass: the bands' state is stale and a glide is moot.
            SnapAll();
            Reset();
        }

        int s = 0;
        while (s < n)
        {
            if (_phase == 0) Advance();
            int len = SmoothingBlock - _phase;
            if (len > n - s) len = n - s;
            Run(left, right, s, len, smoothing: true);
            _phase = (_phase + len) % SmoothingBlock;
            s += len;
        }
    }

    /// <summary>One glide step toward the targets: log frequency and log Q so a sweep moves
    /// evenly per octave, gain in dB. Snaps when within a hair, so a settled engine stops
    /// recomputing and lands exactly on the target.</summary>
    private void Advance()
    {
        double a = _blockAlpha;
        for (int i = 0; i < _bandCount; i++)
        {
            var t = _params[i];
            var c = _current[i];
            if (c.Equals(t)) continue;

            if (c.Type != t.Type || c.SlopeDbPerOct != t.SlopeDbPerOct || c.Routing != t.Routing
                || c.Enabled != t.Enabled || c.Bypassed != t.Bypassed || c.Soloed != t.Soloed)
            {
                c = t;
            }
            else
            {
                double lf = Math.Log(c.FrequencyHz), tf = Math.Log(t.FrequencyHz);
                double lq = Math.Log(c.Q), tq = Math.Log(t.Q);
                lf += (tf - lf) * a;
                lq += (tq - lq) * a;
                double g = c.GainDb + (t.GainDb - c.GainDb) * a;
                bool settled = Math.Abs(tf - lf) < 1e-5 && Math.Abs(tq - lq) < 1e-5 && Math.Abs(t.GainDb - g) < 1e-4;
                c = settled ? t : c with { FrequencyHz = Math.Exp(lf), Q = Math.Exp(lq), GainDb = g };
            }
            _current[i] = c;
            _bands[i].SetParameters(in c, _sampleRate);
        }
    }

    private void SnapAll()
    {
        for (int i = 0; i < Capacity; i++)
        {
            if (_current[i].Equals(_params[i])) continue;
            _current[i] = _params[i];
            _bands[i].SetParameters(in _params[i], _sampleRate);
        }
        _preampGain = _preampTarget;
    }

    private void Run(Span<double> left, Span<double> right, int start, int len, bool smoothing)
    {
        bool soloing = AnySoloed();
        double wetTarget = _bypassed ? 0.0 : 1.0;

        for (int s = start; s < start + len; s++)
        {
            double dryL = left[s];
            double dryR = right[s];
            if (smoothing) _preampGain += (_preampTarget - _preampGain) * _sampleAlpha;
            double l = dryL * _preampGain;
            double r = dryR * _preampGain;

            for (int i = 0; i < _bandCount; i++)
            {
                if (!Audible(i, soloing)) continue;

                switch (_params[i].Routing)
                {
                    case ChannelRouting.Left:
                        l = _bands[i].ProcessSample(l, 0);
                        break;

                    case ChannelRouting.Right:
                        r = _bands[i].ProcessSample(r, 1);
                        break;

                    case ChannelRouting.Mid:
                    {
                        double m = (l + r) * 0.5;
                        double sd = (l - r) * 0.5;
                        m = _bands[i].ProcessSample(m, 0);
                        l = m + sd;
                        r = m - sd;
                        break;
                    }

                    case ChannelRouting.Side:
                    {
                        double m = (l + r) * 0.5;
                        double sd = (l - r) * 0.5;
                        sd = _bands[i].ProcessSample(sd, 1);
                        l = m + sd;
                        r = m - sd;
                        break;
                    }

                    default:
                        l = _bands[i].ProcessSample(l, 0);
                        r = _bands[i].ProcessSample(r, 1);
                        break;
                }
            }

            if (smoothing && (_wet != wetTarget || _wet < 1.0))
            {
                // Equal-gain raised cosine, not the spec's equal-power: wet and dry of an EQ are
                // highly correlated, and an equal-power fade between correlated signals bumps +3 dB.
                _wet = wetTarget > _wet ? Math.Min(1.0, _wet + _wetStep) : Math.Max(0.0, _wet - _wetStep);
                double w = 0.5 - 0.5 * Math.Cos(Math.PI * _wet);
                l = dryL + (l - dryL) * w;
                r = dryR + (r - dryR) * w;
            }

            left[s] = l;
            right[s] = r;
        }
    }

    /// <summary>Composite response in dB, preamp included.</summary>
    public double MagnitudeDb(double freqHz)
    {
        if (Bypassed) return 0.0;
        bool soloing = AnySoloed();
        double db = PreampDb;
        for (int i = 0; i < _bandCount; i++)
        {
            if (Audible(i, soloing)) db += _bands[i].MagnitudeDb(freqHz);
        }
        return db;
    }

    /// <summary>The preamp that stops the current curve clipping: minus the composite peak,
    /// never above 0 dB. Omitting this is why so many pasted presets clip.</summary>
    public double AutoPreampDb()
    {
        double saved = PreampDb;
        PreampDb = 0.0;
        const int n = 512;
        double peak = double.NegativeInfinity;
        int at = 0;
        for (int i = 0; i < n; i++)
        {
            double db = MagnitudeDb(20.0 * Math.Pow(1000.0, i / (n - 1.0)));
            if (db > peak) { peak = db; at = i; }
        }

        // The true maximum of a narrow bell can sit between grid points; golden-section search
        // in log frequency around the best one finds it.
        double lo = Math.Log(20.0) + Math.Log(1000.0) * Math.Max(0, at - 1) / (n - 1.0);
        double hi = Math.Log(20.0) + Math.Log(1000.0) * Math.Min(n - 1, at + 1) / (n - 1.0);
        const double phi = 0.6180339887498949;
        for (int k = 0; k < 40; k++)
        {
            double a = hi - phi * (hi - lo), b = lo + phi * (hi - lo);
            if (MagnitudeDb(Math.Exp(a)) > MagnitudeDb(Math.Exp(b))) hi = b; else lo = a;
        }
        peak = Math.Max(peak, MagnitudeDb(Math.Exp(0.5 * (lo + hi))));
        PreampDb = saved;
        if (double.IsNegativeInfinity(peak) || peak <= 0.0) return 0.0;
        return -peak;
    }
}
