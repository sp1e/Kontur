using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kontur.Dsp;

namespace Kontur.App.Session;

/// <summary>What survives a restart. The measurement is stored as a path and re-read on load,
/// so a file the user deleted or replaced is never shown as if it were still there.</summary>
public sealed record SavedSession(
    Snapshot Current,
    string? MeasurementPath,
    TargetKind TargetKind,
    double TiltDbPerOctave,
    string? TargetPath,
    string? DeviceId,
    string? LastFile,
    bool Loop,
    string Screen);

public static class SessionStore
{
    static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string Folder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Kontur");

    static string FilePath => Path.Combine(Folder, "session.json");

    public static SavedSession? Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return null;
            var s = JsonSerializer.Deserialize<SavedSession>(File.ReadAllText(FilePath), Options);
            return s is null ? null : Sanitise(s);
        }
        catch (Exception)
        {
            // A corrupt or older session file is not worth refusing to start over.
            return null;
        }
    }

    public static void Save(SavedSession s)
    {
        Directory.CreateDirectory(Folder);
        string tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(s, Options));
        File.Move(tmp, FilePath, overwrite: true);
    }

    /// <summary>A hand-edited file must not be able to put the engine out of range.</summary>
    static SavedSession Sanitise(SavedSession s)
    {
        var c = s.Current;
        var bands = new BandParameters[EqEngine.MaxBands];
        for (int i = 0; i < bands.Length; i++)
        {
            bands[i] = c.Bands is not null && i < c.Bands.Length ? c.Bands[i].Clamped(192000.0) : Snapshot.DefaultBand(i);
            if (!Butterworth.IsValidSlope(bands[i].SlopeDbPerOct)) bands[i] = bands[i] with { SlopeDbPerOct = 12 };
        }
        int res = GraphicBands.IsValid(c.GraphicResolution) ? c.GraphicResolution : 31;
        var gains = new double[res];
        for (int i = 0; i < res; i++)
        {
            double g = c.GraphicGains is not null && i < c.GraphicGains.Length ? c.GraphicGains[i] : 0.0;
            gains[i] = double.IsFinite(g) ? Math.Clamp(g, -GraphicBands.RangeDb, GraphicBands.RangeDb) : 0.0;
        }
        var snap = new Snapshot(bands, Math.Clamp(c.BandCount, 0, EqEngine.MaxBands),
                                double.IsFinite(c.PreampDb) ? Math.Clamp(c.PreampDb, -30.0, 12.0) : 0.0,
                                res, gains, c.Bypassed);
        return s with { Current = snap };
    }
}
