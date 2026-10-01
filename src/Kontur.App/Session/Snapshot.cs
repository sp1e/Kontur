using Kontur.Dsp;

namespace Kontur.App.Session;

/// <summary>Everything the listener hears, frozen. Undo, redo, A/B and the saved session
/// are all lists of these.</summary>
public sealed record Snapshot(
    BandParameters[] Bands,
    int BandCount,
    double PreampDb,
    int GraphicResolution,
    double[] GraphicGains,
    bool Bypassed)
{
    public static Snapshot Empty()
    {
        var bands = new BandParameters[EqEngine.MaxBands];
        for (int i = 0; i < bands.Length; i++) bands[i] = DefaultBand(i);
        return new Snapshot(bands, 0, 0.0, 31, new double[31], false);
    }

    /// <summary>Where a new band lands: spread log-evenly 40 Hz - 12 kHz so adding bands one by
    /// one never stacks them on 1 kHz.</summary>
    public static BandParameters DefaultBand(int index)
    {
        double f = 40.0 * Math.Pow(300.0, (index % 8) / 7.0);
        return BandParameters.Default(Math.Round(f, 1)) with { Q = 1.0 };
    }

    public Snapshot Copy() => this with
    {
        Bands = (BandParameters[])Bands.Clone(),
        GraphicGains = (double[])GraphicGains.Clone(),
    };
}
