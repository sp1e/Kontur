using System;

namespace Kontur.Dsp;

/// <summary>One band: up to eight cascaded SVF sections, per channel, plus routing and
/// enablement. Two section arrays because a stereo band filters both channels and they must
/// not share integrator state - sharing it leaks one channel into the other.</summary>
public sealed class EqBand
{
    private readonly SvfCoefficients[] _coeffs = new SvfCoefficients[Butterworth.MaxSections];
    private readonly SvfSection[] _left = new SvfSection[Butterworth.MaxSections];
    private readonly SvfSection[] _right = new SvfSection[Butterworth.MaxSections];
    private int _count;
    private BandParameters _p = BandParameters.Default();
    private double _sampleRate = 48000.0;

    public bool IsActive => _p.Enabled && !_p.Bypassed && _count > 0;

    public ChannelRouting Routing => _p.Routing;

    public BandParameters Parameters => _p;

    /// <summary>Recomputes coefficients and keeps the integrator state - that continuity is why
    /// the SVF was chosen over a biquad. State is cleared only where it has no meaning: on a
    /// sample-rate change, and in sections that were idle before this call.</summary>
    public void SetParameters(in BandParameters p, double sampleRate)
    {
        bool rateChanged = sampleRate != _sampleRate;
        int previous = _count;
        _p = p.Clamped(sampleRate);
        _sampleRate = sampleRate;
        Rebuild();
        if (rateChanged)
        {
            Reset();
            return;
        }
        for (int i = previous; i < _count; i++)
        {
            _left[i].Reset();
            _right[i].Reset();
        }
    }

    private void Rebuild()
    {
        _count = 0;
        switch (_p.Type)
        {
            case FilterType.LowCut:
            case FilterType.HighCut:
            {
                int slope = Butterworth.IsValidSlope(_p.SlopeDbPerOct) ? _p.SlopeDbPerOct : 12;
                Span<double> qs = stackalloc double[Butterworth.MaxSections];
                Butterworth.FillQ(qs, slope);
                int n = Butterworth.BiquadSectionCount(slope);
                for (int i = 0; i < n; i++)
                {
                    _coeffs[_count++] = SvfCoefficients.For(_p.Type, _p.FrequencyHz, 0.0, qs[i], _sampleRate);
                }
                if (Butterworth.HasFirstOrderSection(slope))
                {
                    _coeffs[_count++] = SvfCoefficients.For(_p.Type, _p.FrequencyHz, 0.0, 0.5, _sampleRate);
                }
                break;
            }

            case FilterType.Tilt:
            {
                double half = _p.GainDb * 0.5;
                _coeffs[_count++] = SvfCoefficients.For(FilterType.LowShelf, _p.FrequencyHz, -half, _p.Q, _sampleRate);
                _coeffs[_count++] = SvfCoefficients.For(FilterType.HighShelf, _p.FrequencyHz, half, _p.Q, _sampleRate);
                break;
            }

            default:
                _coeffs[_count++] = SvfCoefficients.For(_p.Type, _p.FrequencyHz, _p.GainDb, _p.Q, _sampleRate);
                break;
        }
    }

    public void Reset()
    {
        for (int i = 0; i < Butterworth.MaxSections; i++)
        {
            _left[i].Reset();
            _right[i].Reset();
        }
    }

    public double ProcessSample(double x, int channel)
    {
        if (channel == 0)
        {
            for (int i = 0; i < _count; i++) x = _left[i].Process(in _coeffs[i], x);
        }
        else
        {
            for (int i = 0; i < _count; i++) x = _right[i].Process(in _coeffs[i], x);
        }
        return x;
    }

    public double MagnitudeDb(double freqHz)
    {
        if (!IsActive) return 0.0;
        double db = 0.0;
        for (int i = 0; i < _count; i++)
        {
            db += _coeffs[i].MagnitudeDb(freqHz, _sampleRate);
        }
        return db;
    }
}
