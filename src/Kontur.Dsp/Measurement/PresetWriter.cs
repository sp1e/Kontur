using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Kontur.Dsp.Measurement;

/// <summary>Writes Equalizer APO parametric text, the format PresetParser reads. Bands APO
/// cannot express exactly - mid/side routing, odd-order cuts - are written as comments with
/// the reason, never silently approximated.</summary>
public static class PresetWriter
{
    public static string Write(double preampDb, IReadOnlyList<BandParameters> bands, int count,
                               IReadOnlyList<BandParameters>? extra = null)
    {
        var sb = new StringBuilder();
        sb.Append("# Kontur export").Append('\n');
        sb.Append("Preamp: ").Append(N(preampDb, 1)).Append(" dB\n");

        int n = 1;
        string channel = "all";
        for (int i = 0; i < count && i < bands.Count; i++) Band(sb, bands[i], ref n, ref channel);
        if (extra is not null)
        {
            foreach (var b in extra)
            {
                if (b.Enabled && b.GainDb != 0.0) Band(sb, b, ref n, ref channel);
            }
        }
        if (channel != "all") sb.Append("Channel: all\n");
        return sb.ToString();
    }

    static void Band(StringBuilder sb, BandParameters b, ref int n, ref string channel)
    {
        if (b.Routing == ChannelRouting.Mid || b.Routing == ChannelRouting.Side)
        {
            sb.Append("# skipped: ").Append(b.Type).Append(" at ").Append(N(b.FrequencyHz, 1))
              .Append(" Hz is ").Append(b.Routing).Append("-routed; Equalizer APO has no mid/side\n");
            return;
        }
        string want = b.Routing switch
        {
            ChannelRouting.Left => "L",
            ChannelRouting.Right => "R",
            _ => "all",
        };
        if (want != channel)
        {
            sb.Append("Channel: ").Append(want).Append('\n');
            channel = want;
        }

        string on = b.Enabled && !b.Bypassed ? "ON" : "OFF";
        string fc = N(b.FrequencyHz, 1);
        string g = N(b.GainDb, 1);
        string q = N(b.Q, 3);

        switch (b.Type)
        {
            case FilterType.Bell:
                Line(sb, ref n, on, "PK Fc " + fc + " Hz Gain " + g + " dB Q " + q);
                break;
            case FilterType.LowShelf:
                Line(sb, ref n, on, "LSC Fc " + fc + " Hz Gain " + g + " dB Q " + q);
                break;
            case FilterType.HighShelf:
                Line(sb, ref n, on, "HSC Fc " + fc + " Hz Gain " + g + " dB Q " + q);
                break;
            case FilterType.Tilt:
                Line(sb, ref n, on, "LSC Fc " + fc + " Hz Gain " + N(-b.GainDb / 2.0, 2) + " dB Q 0.707");
                Line(sb, ref n, on, "HSC Fc " + fc + " Hz Gain " + N(b.GainDb / 2.0, 2) + " dB Q 0.707");
                break;
            case FilterType.LowCut:
            case FilterType.HighCut:
                Cut(sb, ref n, on, b);
                break;
            case FilterType.Notch:
                Line(sb, ref n, on, "NO Fc " + fc + " Hz Q " + q);
                break;
            case FilterType.BandPass:
                Line(sb, ref n, on, "BP Fc " + fc + " Hz Q " + q);
                break;
            case FilterType.AllPass:
                Line(sb, ref n, on, "AP Fc " + fc + " Hz Q " + q);
                break;
        }
    }

    /// <summary>A Kontur cut is a Butterworth cascade; APO gets one HPQ/LPQ per biquad with
    /// the cascade's own Q values, so the slope survives the export.</summary>
    static void Cut(StringBuilder sb, ref int n, string on, BandParameters b)
    {
        string code = b.Type == FilterType.LowCut ? "HPQ" : "LPQ";
        if (Butterworth.HasFirstOrderSection(b.SlopeDbPerOct))
        {
            sb.Append("# skipped: ").Append(b.SlopeDbPerOct).Append(" dB/oct cut at ")
              .Append(N(b.FrequencyHz, 1)).Append(" Hz needs a first-order section APO lacks\n");
            return;
        }
        Span<double> qs = stackalloc double[Butterworth.MaxSections];
        Butterworth.FillQ(qs, b.SlopeDbPerOct);
        for (int i = 0; i < Butterworth.BiquadSectionCount(b.SlopeDbPerOct); i++)
        {
            Line(sb, ref n, on, code + " Fc " + N(b.FrequencyHz, 1) + " Hz Q " + N(qs[i], 4));
        }
    }

    static void Line(StringBuilder sb, ref int n, string on, string body)
    {
        sb.Append("Filter ").Append(n++).Append(": ").Append(on).Append(' ').Append(body).Append('\n');
    }

    static string N(double v, int digits) => Math.Round(v, digits).ToString(CultureInfo.InvariantCulture);
}
