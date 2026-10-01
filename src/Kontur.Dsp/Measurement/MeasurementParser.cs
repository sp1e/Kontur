using System;
using System.Collections.Generic;
using System.Globalization;

namespace Kontur.Dsp.Measurement;

public sealed record ParsedMeasurement(ResponseCurve Curve, string Format, int Points);

/// <summary>Reads the frequency-response formats people actually have on disk:
/// AutoEq CSV (header row naming a frequency and a raw column), REW text export
/// (asterisk comments, whitespace columns, phase optional) and any two-column Hz/dB list.
/// Swedish-locale exports with semicolon separators and decimal commas are accepted.
/// Nothing is guessed: a file that does not yield at least two numeric pairs is rejected.</summary>
public static class MeasurementParser
{
    public static ParsedMeasurement Parse(string text)
    {
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

        bool rew = false;
        int levelColumn = 1;
        bool headerSeen = false;
        string format = "Generic 2-column";
        var f = new List<double>();
        var db = new List<double>();

        foreach (var raw in lines)
        {
            string line = raw.Trim();
            if (line.Length == 0) continue;
            if (line[0] == '*')
            {
                rew = true;
                continue;
            }
            if (line[0] == '#' || line.StartsWith("//", StringComparison.Ordinal)) continue;

            string[] cells = Split(line);
            if (cells.Length < 2) continue;

            if (!TryNumber(cells[0], out double hz))
            {
                // A header row. Only the first one counts; later text rows are noise.
                if (!headerSeen)
                {
                    headerSeen = true;
                    levelColumn = LevelColumn(cells, out bool autoEq);
                    if (autoEq) format = "AutoEq CSV";
                }
                continue;
            }

            if (levelColumn >= cells.Length) continue;
            if (!TryNumber(cells[levelColumn], out double level)) continue;
            f.Add(hz);
            db.Add(level);
        }

        if (rew && format != "AutoEq CSV") format = "REW export";
        if (f.Count < 2) throw new FormatException("no frequency/level pairs found");

        var curve = new ResponseCurve(f, db);
        return new ParsedMeasurement(curve, format, curve.Count);
    }

    static string[] Split(string line)
    {
        char sep;
        if (line.IndexOf(';') >= 0) sep = ';';
        else if (line.IndexOf('\t') >= 0) sep = '\t';
        else if (line.IndexOf(',') >= 0 && !LooksLikeDecimalCommaPair(line)) sep = ',';
        else sep = ' ';

        var parts = line.Split(sep, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (sep != ',')
        {
            for (int i = 0; i < parts.Length; i++) parts[i] = parts[i].Replace(',', '.');
        }
        return parts;
    }

    /// <summary>"20,5 -3,2" is two numbers with decimal commas, not a comma-separated row.</summary>
    static bool LooksLikeDecimalCommaPair(string line) => line.IndexOf(' ') > 0 && line.IndexOf(", ", StringComparison.Ordinal) < 0;

    static int LevelColumn(string[] header, out bool autoEq)
    {
        autoEq = false;
        bool hasFrequency = false;
        int raw = -1;
        for (int i = 0; i < header.Length; i++)
        {
            string h = header[i].Trim().Trim('"').ToLowerInvariant();
            if (h == "frequency" || h == "freq" || h == "hz" || h.StartsWith("freq", StringComparison.Ordinal)) hasFrequency = true;
            if (h == "raw" && raw < 0) raw = i;
        }
        if (hasFrequency && raw > 0)
        {
            autoEq = true;
            return raw;
        }
        return 1;
    }

    static bool TryNumber(string s, out double value)
        => double.TryParse(s.Trim().Trim('"'), NumberStyles.Float, CultureInfo.InvariantCulture, out value)
           && double.IsFinite(value);
}
