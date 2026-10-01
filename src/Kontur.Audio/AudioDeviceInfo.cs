using System;

namespace Kontur.Audio;

/// <summary>What the UI needs to know about one render endpoint. SupportedExclusive lists the
/// (rate, bits) pairs the device will accept in exclusive mode - empty means shared mode only,
/// which is what a Bluetooth link usually gives you.</summary>
public sealed record AudioDeviceInfo(
    string Id,
    string Name,
    int MixSampleRate,
    int MixChannels,
    bool IsDefault,
    ExclusiveFormat[] SupportedExclusive)
{
    public bool ExclusiveSupported => SupportedExclusive.Length > 0;

    public ExclusiveFormat? BestExclusive
    {
        get
        {
            ExclusiveFormat? best = null;
            foreach (var f in SupportedExclusive)
            {
                if (best is null ||
                    f.SampleRate > best.Value.SampleRate ||
                    (f.SampleRate == best.Value.SampleRate && f.Bits > best.Value.Bits))
                {
                    best = f;
                }
            }
            return best;
        }
    }
}

public readonly record struct ExclusiveFormat(int SampleRate, int Bits)
{
    public override string ToString() => SampleRate + " Hz / " + Bits + "-bit";
}
