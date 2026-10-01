using System;
using System.Globalization;
using Kontur.Dsp;

namespace Kontur.Offline;

public static class Program
{
    public static int Main(string[] args)
    {
        if (args.Length == 1 && string.Equals(args[0], "devices", StringComparison.OrdinalIgnoreCase))
        {
            return DeviceProbe.Run();
        }

        if (args.Length < 2)
        {
            Console.Error.WriteLine("usage: Kontur.Offline <in.wav> <out.wav> [type:freq:gain:q ...]");
            Console.Error.WriteLine("  example: Kontur.Offline in.wav out.wav Bell:1000:-6:2 HighShelf:8000:3:0.707");
            return 1;
        }

        var input = WavIo.Read(args[0]);
        var engine = new EqEngine { SampleRate = input.SampleRate };
        var inv = CultureInfo.InvariantCulture;

        int band = 0;
        for (int i = 2; i < args.Length && band < EqEngine.MaxBands; i++)
        {
            string[] parts = args[i].Split(':');
            if (parts.Length != 4)
            {
                Console.Error.WriteLine($"bad band spec '{args[i]}' - expected type:freq:gain:q");
                return 1;
            }
            if (!Enum.TryParse(parts[0], ignoreCase: true, out FilterType type))
            {
                Console.Error.WriteLine($"unknown filter type '{parts[0]}'");
                return 1;
            }
            engine.SetBand(band, BandParameters.Default() with
            {
                Type = type,
                FrequencyHz = double.Parse(parts[1], inv),
                GainDb = double.Parse(parts[2], inv),
                Q = double.Parse(parts[3], inv),
            });
            band++;
        }
        engine.BandCount = band;
        engine.PreampDb = engine.AutoPreampDb();

        engine.ProcessBlock(input.Left, input.Right);
        WavIo.Write(args[1], input);

        Console.WriteLine(
            $"{band} band(s), {input.SampleRate} Hz, {input.Left.Length} frames, " +
            $"preamp {engine.PreampDb:F2} dB -> {args[1]}");
        return 0;
    }
}

