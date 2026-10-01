using System.IO;
using System.Text;
using System.Text.Json;
using Kontur.App.Session;
using Kontur.Audio;
using Kontur.Dsp;

namespace Kontur.App.Bridge;

/// <summary>Serialises the session into the "state" message. Every curve in it was computed
/// by the engine; the page only maps (frequency, dB) to pixels. NaN - a measurement with no
/// data at that frequency - goes out as null so the page can leave a gap.</summary>
public static class StateWriter
{
    public static string Hello()
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteString("type", "hello");
            w.WriteNumber("maxBands", EqEngine.MaxBands);
            w.WriteNumber("graphicRange", GraphicBands.RangeDb);
            Numbers(w, "grid", EqSession.Grid, 2);
            w.WriteStartObject("graphicLayouts");
            foreach (int r in GraphicBands.Resolutions)
            {
                w.WriteStartObject(r.ToString());
                Numbers(w, "freqs", GraphicBands.Frequencies(r), 2);
                w.WriteStartArray("labels");
                foreach (var l in GraphicBands.Labels(r)) w.WriteStringValue(l);
                w.WriteEndArray();
                w.WriteEndObject();
            }
            w.WriteEndObject();
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    public static string State(EqSession s, KonturPlayer player, string? deviceId, string screen)
    {
        var grid = EqSession.Grid;
        var snap = s.Current;
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteString("type", "state");
            w.WriteString("screen", screen);
            w.WriteNumber("sampleRate", s.SampleRate);

            Curve(w, "composite", grid, s.CompositeDb);
            Curve(w, "parametric", grid, f => snap.Bypassed ? 0.0 : s.ParametricDb(f));
            Curve(w, "graphic", grid, f => snap.Bypassed ? 0.0 : s.GraphicDb(f));

            w.WriteNumber("bandCount", snap.BandCount);
            w.WriteStartArray("bands");
            for (int i = 0; i < snap.BandCount; i++)
            {
                var b = snap.Bands[i];
                w.WriteStartObject();
                w.WriteString("type", b.Type.ToString());
                w.WriteNumber("freq", Math.Round(b.FrequencyHz, 2));
                w.WriteNumber("gain", Math.Round(b.GainDb, 2));
                w.WriteNumber("q", Math.Round(b.Q, 3));
                w.WriteNumber("slope", b.SlopeDbPerOct);
                w.WriteString("routing", b.Routing.ToString());
                w.WriteBoolean("enabled", b.Enabled);
                w.WriteBoolean("bypassed", b.Bypassed);
                w.WriteBoolean("soloed", b.Soloed);
                int idx = i;
                Curve(w, "curve", grid, f => s.BandDb(idx, f));
                w.WriteEndObject();
            }
            w.WriteEndArray();

            w.WriteNumber("preamp", Math.Round(snap.PreampDb, 2));
            w.WriteNumber("suggestedPreamp", s.SuggestedPreampDb());
            Num(w, "peak", s.PeakDb(), 2);
            w.WriteBoolean("bypass", snap.Bypassed);
            w.WriteString("slot", s.ActiveSlot == 0 ? "A" : "B");
            w.WriteBoolean("canUndo", s.CanUndo);
            w.WriteBoolean("canRedo", s.CanRedo);

            w.WriteNumber("graphicRes", snap.GraphicResolution);
            Numbers(w, "graphicGains", snap.GraphicGains, 1);

            Measurement(w, s, grid);
            Target(w, s, grid);
            Player(w, player, deviceId);

            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    static void Measurement(Utf8JsonWriter w, EqSession s, double[] grid)
    {
        var m = s.Measurement;
        if (m is null)
        {
            w.WriteNull("measurement");
            return;
        }
        double offset = s.MeasurementOffset();
        w.WriteStartObject("measurement");
        w.WriteString("file", m.File);
        w.WriteString("format", m.Format);
        w.WriteNumber("points", m.Points);
        w.WriteString("imported", m.Imported.ToString("yyyy-MM-dd HH:mm"));
        w.WriteString("hash", m.Hash);
        Num(w, "minHz", m.Curve.MinFrequency, 1);
        Num(w, "maxHz", m.Curve.MaxFrequency, 1);
        Num(w, "offset", offset, 2);
        // Each aligned on its own: "raw" must not jump vertically when a band moves, and
        // "predicted" sits on the target where the residual is measured.
        double rawOffset = Kontur.Dsp.Measurement.Correction.AlignmentOffset(m.Curve, s.Target.At, _ => 0.0);
        Curve(w, "raw", grid, f => m.Curve.At(f) + rawOffset);
        Curve(w, "predicted", grid, f => m.Curve.At(f) + offset + s.CompositeDb(f));
        var r = s.Residual();
        if (r is { } st)
        {
            Num(w, "rms", st.RmsDb, 2);
            Num(w, "worst", st.WorstDb, 2);
            Num(w, "worstHz", st.WorstHz, 0);
        }
        w.WriteEndObject();
    }

    static void Target(Utf8JsonWriter w, EqSession s, double[] grid)
    {
        var t = s.Target;
        w.WriteStartObject("target");
        w.WriteString("kind", t.Kind.ToString());
        w.WriteNumber("tilt", t.TiltDbPerOctave);
        w.WriteString("file", t.File);
        Curve(w, "curve", grid, t.At);
        w.WriteEndObject();
    }

    static void Player(Utf8JsonWriter w, KonturPlayer p, string? deviceId)
    {
        w.WriteStartObject("player");
        w.WriteBoolean("playing", p.IsPlaying);
        w.WriteString("mode", p.Mode.ToString());
        w.WriteNumber("sampleRate", p.SampleRate);
        w.WriteNumber("bufferMs", p.BufferMs);
        w.WriteString("format", p.OutputFormat);
        w.WriteString("device", p.DeviceName);
        w.WriteString("deviceId", deviceId ?? "");
        w.WriteString("file", p.FileName);
        w.WriteBoolean("loop", p.Loop);
        Num(w, "duration", p.DurationSeconds, 2);
        w.WriteEndObject();
    }

    static void Curve(Utf8JsonWriter w, string name, double[] grid, Func<double, double> f)
    {
        w.WriteStartArray(name);
        foreach (double x in grid)
        {
            double v = f(x);
            if (double.IsFinite(v)) w.WriteNumberValue(Math.Round(v, 2));
            else w.WriteNullValue();
        }
        w.WriteEndArray();
    }

    static void Numbers(Utf8JsonWriter w, string name, IEnumerable<double> values, int digits)
    {
        w.WriteStartArray(name);
        foreach (double v in values) w.WriteNumberValue(Math.Round(v, digits));
        w.WriteEndArray();
    }

    static void Num(Utf8JsonWriter w, string name, double v, int digits)
    {
        if (double.IsFinite(v)) w.WriteNumber(name, Math.Round(v, digits));
        else w.WriteNull(name);
    }
}
