using System;
using System.Collections.Generic;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Kontur.Audio;

/// <summary>Enumerates WASAPI render endpoints and probes what each will accept in exclusive
/// mode. Probing is the only honest way to know: a device advertises nothing useful up front,
/// and the same headphone offers different formats over USB than over Bluetooth.</summary>
public static class Devices
{
    static readonly int[] Rates = { 44100, 48000, 88200, 96000, 176400, 192000 };
    static readonly int[] Depths = { 16, 24, 32 };

    public static IReadOnlyList<AudioDeviceInfo> Render(bool probeExclusive = true)
    {
        var list = new List<AudioDeviceInfo>();
        using var mm = new MMDeviceEnumerator();

        string defaultId = "";
        try
        {
            using var def = mm.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            defaultId = def.ID;
        }
        catch (Exception)
        {
            // No default endpoint configured; every device simply reports IsDefault false.
        }

        foreach (var device in mm.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
        {
            int rate = 48000;
            int channels = 2;
            try
            {
                using var client = device.CreateAudioClient();
                var mix = client.MixFormat;
                rate = mix.SampleRate;
                channels = mix.Channels;
            }
            catch (Exception)
            {
                // Endpoint refused to describe itself; fall back to the defaults above.
            }

            var formats = probeExclusive ? Probe(device, channels) : Array.Empty<ExclusiveFormat>();
            list.Add(new AudioDeviceInfo(device.ID, device.FriendlyName, rate, channels,
                                         device.ID == defaultId, formats));
        }
        return list;
    }

    static ExclusiveFormat[] Probe(MMDevice device, int channels)
    {
        var found = new List<ExclusiveFormat>();
        AudioClient client;
        try
        {
            client = device.CreateAudioClient();
        }
        catch (Exception)
        {
            return found.ToArray();
        }

        using var owned = client;
        foreach (int rate in Rates)
        {
            foreach (int bits in Depths)
            {
                WaveFormat wf;
                try
                {
                    wf = bits == 32
                        ? WaveFormat.CreateIeeeFloatWaveFormat(rate, channels)
                        : new WaveFormatExtensible(rate, bits, channels);
                }
                catch (Exception)
                {
                    continue;
                }

                try
                {
                    if (client.IsFormatSupported(AudioClientShareMode.Exclusive, wf))
                    {
                        found.Add(new ExclusiveFormat(rate, bits));
                    }
                }
                catch (Exception)
                {
                    // Exclusive mode unavailable on this endpoint - normal over Bluetooth.
                }
            }
        }
        return found.ToArray();
    }

    public static MMDevice? ById(string id)
    {
        using var mm = new MMDeviceEnumerator();
        foreach (var d in mm.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
        {
            if (d.ID == id) return d;
        }
        return null;
    }
}
