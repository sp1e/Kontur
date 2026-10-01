using System;
using Kontur.Audio;

namespace Kontur.Offline;

/// <summary>Prints every WASAPI render endpoint and what it will accept in exclusive mode.
/// Probing is the only honest way to know what a device can do.</summary>
public static class DeviceProbe
{
    public static int Run()
    {
        foreach (var d in Devices.Render())
        {
            string mark = d.IsDefault ? "  [DEFAULT]" : "";
            Console.WriteLine(d.Name + mark);
            Console.WriteLine("    mix format   " + d.MixSampleRate + " Hz, " + d.MixChannels + " ch");
            if (d.ExclusiveSupported)
            {
                Console.WriteLine("    exclusive    YES   best " + d.BestExclusive);
                Console.WriteLine("    formats      " + string.Join(", ", d.SupportedExclusive));
            }
            else
            {
                Console.WriteLine("    exclusive    no    (shared mode only)");
            }
            Console.WriteLine();
        }
        return 0;
    }
}
