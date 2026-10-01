using System;
using System.Collections.Generic;
using System.Globalization;

namespace Kontur.Dsp.Measurement;

public sealed record ParsedPreset(double PreampDb, IReadOnlyList<BandParameters> Bands, int Skipped);

/// <summary>Reads Equalizer APO parametric lines - the format AutoEq publishes as
/// ParametricEQ.txt:
///   Preamp: -6.2 dB
///   Filter 1: ON PK Fc 105 Hz Gain -3.2 dB Q 0.70
/// Filter kinds Kontur has no equivalent for are counted in Skipped, never approximated.</summary>
public static class PresetParser
{
    public static ParsedPreset Parse(string text)
    {
        double preamp = 0.0;
        var bands = new List<BandParameters>();
        int skipped = 0;
        var routing = ChannelRouting.Stereo;

        foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
        {
            string line = raw.Trim();
            if (line.StartsWith("Preamp:", StringComparison.OrdinalIgnoreCase))
            {
                var t = Tokens(line.Substring(7));
                if (t.Length > 0 && Num(t[0], out double p)) preamp = p;
                continue;
            }
            if (line.StartsWith("Channel:", StringComparison.OrdinalIgnoreCase))
            {
                string c = line.Substring(8).Trim().ToUpperInvariant();
                routing = c == "L" ? ChannelRouting.Left : c == "R" ? ChannelRouting.Right : ChannelRouting.Stereo;
                continue;
            }
            if (!line.StartsWith("Filter", StringComparison.OrdinalIgnoreCase)) continue;

            int colon = line.IndexOf(':');
            if (colon < 0) continue;
            var tok = Tokens(line.Substring(colon + 1));
            if (tok.Length < 2) continue;

            bool on = tok[0].Equals("ON", StringComparison.OrdinalIgnoreCase);
            var kind = Kind(tok[1], out int slope);
            if (kind is null)
            {
                skipped++;
                continue;
            }

            double fc = Field(tok, "Fc", double.NaN);
            if (!double.IsFinite(fc))
            {
                skipped++;
                continue;
            }
            double gain = Field(tok, "Gain", 0.0);
            double q = Field(tok, "Q", kind == FilterType.Bell || kind == FilterType.Notch ? 1.0 : 0.707);

            bands.Add(BandParameters.Default(fc) with
            {
                Type = kind.Value,
                GainDb = gain,
                Q = q,
                SlopeDbPerOct = slope,
                Enabled = on,
                Routing = routing,
            });
        }

        var merged = MergeCascades(bands);
        if (merged.Count > EqEngine.MaxBands)
        {
            skipped += merged.Count - EqEngine.MaxBands;
            merged.RemoveRange(EqEngine.MaxBands, merged.Count - EqEngine.MaxBands);
        }
        return new ParsedPreset(preamp, merged, skipped);
    }

    /// <summary>Consecutive HPQ/LPQ lines at one frequency whose Q values are exactly a
    /// Butterworth cascade are one steep cut - which is how PresetWriter exports them.</summary>
    static List<BandParameters> MergeCascades(List<BandParameters> bands)
    {
        var result = new List<BandParameters>(bands.Count);
        int i = 0;
        while (i < bands.Count)
        {
            var b = bands[i];
            int j = i + 1;
            bool cut = b.Type == FilterType.LowCut || b.Type == FilterType.HighCut;
            while (cut && j < bands.Count && bands[j].Type == b.Type
                   && bands[j].FrequencyHz == b.FrequencyHz && bands[j].Enabled == b.Enabled
                   && bands[j].Routing == b.Routing)
            {
                j++;
            }

            int k = j - i;
            if (k > 1 && IsButterworth(bands, i, k))
            {
                result.Add(b with { SlopeDbPerOct = 12 * k, Q = 0.707 });
                i = j;
                continue;
            }
            result.Add(b);
            i++;
        }
        return result;
    }

    static bool IsButterworth(List<BandParameters> bands, int start, int count)
    {
        int slope = 12 * count;
        if (!Butterworth.IsValidSlope(slope) || Butterworth.BiquadSectionCount(slope) != count) return false;
        Span<double> qs = stackalloc double[Butterworth.MaxSections];
        Butterworth.FillQ(qs, slope);
        for (int i = 0; i < count; i++)
        {
            if (Math.Abs(bands[start + i].Q - qs[i]) > 0.01) return false;
        }
        return true;
    }

    static FilterType? Kind(string code, out int slope)
    {
        slope = 12;
        switch (code.ToUpperInvariant())
        {
            case "PK":
            case "PEQ":
                return FilterType.Bell;
            case "LS":
            case "LSC":
            case "LSQ":
                return FilterType.LowShelf;
            case "HS":
            case "HSC":
            case "HSQ":
                return FilterType.HighShelf;
            case "HP":
            case "HPQ":
                return FilterType.LowCut;
            case "LP":
            case "LPQ":
                return FilterType.HighCut;
            case "NO":
                return FilterType.Notch;
            case "BP":
                return FilterType.BandPass;
            case "AP":
                return FilterType.AllPass;
            default:
                return null;
        }
    }

    static string[] Tokens(string s)
        => s.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);

    static double Field(string[] tok, string key, double fallback)
    {
        for (int i = 0; i + 1 < tok.Length; i++)
        {
            if (tok[i].Equals(key, StringComparison.OrdinalIgnoreCase) && Num(tok[i + 1], out double v)) return v;
        }
        return fallback;
    }

    static bool Num(string s, out double v)
        => double.TryParse(s.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out v)
           && double.IsFinite(v);
}
