using System;
using Kontur.Dsp;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Kontur.Audio;

public enum StreamMode { Stopped, Shared, Exclusive }

/// <summary>Plays a file through the EQ to a chosen endpoint. Exclusive mode is attempted first
/// when the device accepts the format and falls back to shared rather than failing - the UI is
/// told which one it actually got, because a silent downgrade is the kind of lie this project
/// exists to avoid.</summary>
public sealed class KonturPlayer : IDisposable
{
    WasapiOut? _out;
    AudioFileReader? _file;
    EqSampleProvider? _eq;
    MMDevice? _device;

    public EqEngine Engine { get; } = new EqEngine();

    public StreamMode Mode { get; private set; } = StreamMode.Stopped;

    public int SampleRate { get; private set; }

    public int LatencyMs { get; private set; }

    public string DeviceName { get; private set; } = "";

    public bool IsPlaying => _out is not null && _out.PlaybackState == PlaybackState.Playing;

    public (float In, float Out) TakePeaks() => _eq is null ? (0f, 0f) : _eq.TakePeaks();

    public void Play(string filePath, string? deviceId = null, int requestedLatencyMs = 30)
    {
        Stop();

        _device = deviceId is null ? DefaultDevice() : (Devices.ById(deviceId) ?? DefaultDevice());
        if (_device is null) throw new InvalidOperationException("no active render endpoint");
        DeviceName = _device.FriendlyName;

        _file = new AudioFileReader(filePath);
        _eq = new EqSampleProvider(_file, Engine);
        SampleRate = _file.WaveFormat.SampleRate;

        bool exclusiveOk;
        try
        {
            var probe = new WaveFormatExtensible(SampleRate, 24, _file.WaveFormat.Channels);
            exclusiveOk = _device.AudioClient.IsFormatSupported(AudioClientShareMode.Exclusive, probe);
        }
        catch (Exception)
        {
            exclusiveOk = false;
        }

        if (exclusiveOk)
        {
            try
            {
                _out = new WasapiOut(_device, AudioClientShareMode.Exclusive, true, requestedLatencyMs);
                _out.Init(_eq);
                Mode = StreamMode.Exclusive;
            }
            catch (Exception)
            {
                if (_out is not null) { _out.Dispose(); _out = null; }
            }
        }

        if (_out is null)
        {
            _out = new WasapiOut(_device, AudioClientShareMode.Shared, true, requestedLatencyMs);
            _out.Init(_eq);
            Mode = StreamMode.Shared;
        }

        LatencyMs = requestedLatencyMs;
        _out.Play();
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
    }

    public void Dispose() => Stop();
}
