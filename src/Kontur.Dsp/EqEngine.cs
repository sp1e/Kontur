using System;

namespace Kontur.Dsp;

/// <summary>The band list and the process path. Solo is global: if any band is soloed, only
/// soloed bands are audible.</summary>
public sealed class EqEngine
{
    /// <summary>The parametric limit. A graphic bank is the one caller that asks for more
    /// (31 ISO bands), through the capacity constructor.</summary>
    public const int MaxBands = 20;

    private readonly EqBand[] _bands;
    private readonly BandParameters[] _params;
    private double _sampleRate = 48000.0;
    private int _bandCount;
    private double _preampGain = 1.0;

    public EqEngine() : this(MaxBands)
    {
    }

    public EqEngine(int capacity)
    {
        Capacity = capacity < 1 ? 1 : capacity;
        _bands = new EqBand[Capacity];
        _params = new BandParameters[Capacity];
        for (int i = 0; i < Capacity; i++)
        {
            _bands[i] = new EqBand();
            _params[i] = BandParameters.Default();
            _bands[i].SetParameters(in _params[i], _sampleRate);
        }
    }

    public int Capacity { get; }

    public double SampleRate
    {
        get => _sampleRate;
        set
        {
            _sampleRate = value;
            for (int i = 0; i < Capacity; i++)
            {
                _bands[i].SetParameters(in _params[i], _sampleRate);
            }
        }
    }

    public int BandCount
    {
        get => _bandCount;
        set => _bandCount = value < 0 ? 0 : (value > Capacity ? Capacity : value);
    }

    public double PreampDb
    {
        get => 20.0 * Math.Log10(_preampGain);
        set => _preampGain = Math.Pow(10.0, value / 20.0);
    }

    public bool Bypassed { get; set; }

    public void SetBand(int index, in BandParameters p)
    {
        if (index < 0 || index >= Capacity) return;
        _params[index] = p.Clamped(_sampleRate);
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
        if (Bypassed) return;
        bool soloing = AnySoloed();
        int n = left.Length < right.Length ? left.Length : right.Length;

        for (int s = 0; s < n; s++)
        {
            double l = left[s] * _preampGain;
            double r = right[s] * _preampGain;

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
        double peak = double.NegativeInfinity;
        for (int i = 0; i < 512; i++)
        {
            double db = MagnitudeDb(20.0 * Math.Pow(1000.0, i / 511.0));
            if (db > peak) peak = db;
        }
        PreampDb = saved;
        if (double.IsNegativeInfinity(peak) || peak <= 0.0) return 0.0;
        return -peak;
    }
}
