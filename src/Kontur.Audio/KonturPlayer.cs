using System;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace Kontur.Audio;

public enum StreamMode { Stopped, Shared, Exclusive }

/// <summary>Plays a file through the EQ to a chosen endpoint. Exclusive mode is attempted first
/// when the device accepts the format and falls back to shared rather than failing - the UI is
/// told which one it actually got, because a silent downgrade is the kind of lie this project
/// exists to avoid.</summary>
public sealed class KonturPlayer : IDisposable
{
    WasapiPlayer? _out;
    LoopingReader? _file;
    EqSampleProvider? _eq;
    MMDevice? _device;
    bool _loop = true;

    public EqChain Chain { get; } = new EqChain();

    public StreamMode Mode { get; private set; } = StreamMode.Stopped;

    public int SampleRate { get; private set; }

    /// <summary>The buffer length WASAPI granted. Not the end-to-end latency: the device and,
    /// over Bluetooth, the codec add their own, and neither is observable from here.</summary>
    public int BufferMs { get; private set; }

    public string FileName { get; private set; } = "";

    /// <summary>The sample format the device receives, e.g. "24-bit PCM" - after any bit-depth
    /// conversion the player inserted, so it can differ from the file's.</summary>
    public string OutputFormat { get; private set; } = "";

    public bool Loop
    {
        get => _loop;
        set
        {
            _loop = value;
            if (_file is not null) _file.Loop = value;
        }
    }

    public double PositionSeconds => _file?.PositionSeconds ?? 0.0;

    public double DurationSeconds => _file?.DurationSeconds ?? 0.0;

    public string DeviceName { get; private set; } = "";

    public bool IsPlaying => _out is not null && _out.PlaybackState == PlaybackState.Playing;

    public (float In, float Out) TakePeaks() => _eq is null ? (0f, 0f) : _eq.TakePeaks();

    public void Play(string filePath, string? deviceId = null, int requestedLatencyMs = 30)
    {
        Stop();

        _device = deviceId is null ? DefaultDevice() : (Devices.ById(deviceId) ?? DefaultDevice());
        if (_device is null) throw new InvalidOperationException("no active render endpoint");
        DeviceName = _device.FriendlyName;

        _file = new LoopingReader(filePath) { Loop = Loop };
        FileName = System.IO.Path.GetFileName(filePath);
        _eq = new EqSampleProvider(_file, Chain);
        SampleRate = _file.WaveFormat.SampleRate;
        var source = new SampleToWaveProvider(_eq);

        // Exclusive first. The capability check runs before Init, so a device that would need
        // the sample rate converted (exclusive never resamples) is declined rather than thrown at.
        _out = TryOpen(source, exclusive: true, requestedLatencyMs);
        Mode = StreamMode.Exclusive;
        if (_out is null)
        {
            _out = TryOpen(source, exclusive: false, requestedLatencyMs)
                   ?? throw new InvalidOperationException($"{DeviceName} refused the stream in shared mode too");
            Mode = StreamMode.Shared;
        }

        // What the engine granted, which can differ from what was asked for.
        BufferMs = _out.LatencyMilliseconds;
        OutputFormat = Describe(_out.OutputWaveFormat);
        _out.Play();
    }

    WasapiPlayer? TryOpen(IWaveProvider source, bool exclusive, int latencyMs)
    {
        var builder = new WasapiPlayerBuilder()
            .WithDevice(_device!)
            .WithLatency(latencyMs)
            .WithMmcssThreadPriority("Pro Audio");
        builder = exclusive ? builder.WithExclusiveMode() : builder.WithSharedMode();

        WasapiPlayer? player = null;
        try
        {
            player = builder.Build();
            if (!player.GetPlaybackCapability(source.WaveFormat).Supported)
            {
                player.Dispose();
                return null;
            }
            player.Init(source);
            return player;
        }
        catch (Exception) when (exclusive)
        {
            // Another application holds the device, or the driver rejected the format late.
            player?.Dispose();
            return null;
        }
    }

    static string Describe(WaveFormat wf)
    {
        bool isFloat = wf.Encoding == WaveFormatEncoding.IeeeFloat
            || (wf is WaveFormatExtensible ext && ext.SubFormat == AudioMediaSubtypes.MEDIASUBTYPE_IEEE_FLOAT);
        return $"{wf.BitsPerSample}-bit {(isFloat ? "float" : "PCM")}";
    }

    static MMDevice? DefaultDevice()
    {
        using var mm = new MMDeviceEnumerator();
        try { return mm.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia); }
        catch (Exception) { return null; }
    }

    public void Stop()
    {
        try { if (_out is not null) _out.Stop(); } catch (Exception) { }
        if (_out is not null) { _out.Dispose(); _out = null; }
        if (_file is not null) { _file.Dispose(); _file = null; }
        _eq = null;
        if (_device is not null) { _device.Dispose(); _device = null; }
        Mode = StreamMode.Stopped;
        OutputFormat = "";
    }

    public void Dispose() => Stop();
}
