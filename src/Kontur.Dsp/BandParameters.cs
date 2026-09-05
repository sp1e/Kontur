namespace Kontur.Dsp;

/// <summary>One band's settings. Immutable: the audio thread reads a snapshot, never a
/// mutable object.</summary>
public readonly record struct BandParameters(
    FilterType Type,
    double FrequencyHz,
    double GainDb,
    double Q,
    int SlopeDbPerOct,
    ChannelRouting Routing,
    bool Enabled,
    bool Bypassed,
    bool Soloed)
{
    public const double MinFrequencyHz = 10.0;
    public const double MaxFrequencyHz = 24000.0;
    public const double MinGainDb = -30.0;
    public const double MaxGainDb = 30.0;
    public const double MinQ = 0.025;
    public const double MaxQ = 40.0;

    public static BandParameters Default(double frequencyHz = 1000.0) => new(
        FilterType.Bell, frequencyHz, 0.0, 0.707, 12,
        ChannelRouting.Stereo, Enabled: true, Bypassed: false, Soloed: false);

    /// <summary>Clamps every continuous field into range. Called before the audio thread ever
    /// sees the value, so the process path never validates.</summary>
    public BandParameters Clamped(double sampleRate)
    {
        double nyquistLimit = sampleRate * 0.495;
        double maxF = MaxFrequencyHz < nyquistLimit ? MaxFrequencyHz : nyquistLimit;
        double f = FrequencyHz < MinFrequencyHz ? MinFrequencyHz : (FrequencyHz > maxF ? maxF : FrequencyHz);
        double g = GainDb < MinGainDb ? MinGainDb : (GainDb > MaxGainDb ? MaxGainDb : GainDb);
        double q = Q < MinQ ? MinQ : (Q > MaxQ ? MaxQ : Q);
        return this with { FrequencyHz = f, GainDb = g, Q = q };
    }
}
