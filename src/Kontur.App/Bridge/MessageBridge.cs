using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using Kontur.App.Session;
using Kontur.Audio;
using Kontur.Dsp;
using Kontur.Dsp.Measurement;

namespace Kontur.App.Bridge;

/// <summary>Host side of the page protocol. Every inbound message is validated here - the page
/// is trusted with nothing but its own pixels. After any edit the new state is pushed to the
/// audio thread and back to the page in that order, so the page never draws a curve the
/// listener is not already hearing.</summary>
public sealed class MessageBridge
{
    readonly Action<string> _post;
    readonly IHostDialogs _dialogs;
    readonly KonturPlayer _player = new();
    readonly EqSession _session;

    string? _deviceId;
    string? _lastFile;
    string _screen = "parametric";

    public MessageBridge(Action<string> post, IHostDialogs dialogs)
    {
        _post = post;
        _dialogs = dialogs;

        var saved = SessionStore.Load();
        _session = new EqSession(saved?.Current);
        if (saved is not null)
        {
            _deviceId = saved.DeviceId;
            _lastFile = saved.LastFile is not null && File.Exists(saved.LastFile) ? saved.LastFile : null;
            _player.Loop = saved.Loop;
            _screen = saved.Screen is "parametric" or "graphic" or "correction" ? saved.Screen : "parametric";
            TryRestoreMeasurement(saved.MeasurementPath);
            RestoreTarget(saved);
        }
        _player.Chain.Publish(_session.ToChainState());
    }

    public bool Dirty { get; private set; }

    public bool IsPlaying => _player.IsPlaying;

    // ---- inbound ----

    public void Handle(string json, IReadOnlyList<string> droppedPaths)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var m = doc.RootElement;
            string type = Str(m, "type") ?? "";
            Route(type, m, droppedPaths);
        }
        catch (Exception ex)
        {
            // The page boundary: a bad file, a busy device or a malformed message becomes a
            // message the user can read, never a crashed host. NAudio reports device faults as
            // COMException, which no narrower filter would catch.
            Error(ex.Message);
        }
    }

    void Route(string type, JsonElement m, IReadOnlyList<string> dropped)
    {
        switch (type)
        {
            case "ready":
                _post(StateWriter.Hello());
                PostState();
                RefreshDevices();
                return;

            case "beginGesture": _session.BeginGesture(); return;
            case "setBand": SetBand(m); break;
            case "addBand": AddBand(m); break;
            case "removeBand": RemoveBand(Int(m, "index", -1)); break;
            case "setBandCount":
                Edit(s => s with { BandCount = Math.Clamp(Int(m, "n", s.BandCount), 0, EqEngine.MaxBands) });
                break;
            case "resetParametric": Edit(s => Snapshot.Empty() with { GraphicResolution = s.GraphicResolution, GraphicGains = s.GraphicGains }); break;
            case "setPreamp": Edit(s => s with { PreampDb = Math.Clamp(Num(m, "db", s.PreampDb), -30.0, 12.0) }, !Bool(m, "live")); break;
            case "autoPreamp": Edit(s => s with { PreampDb = _session.SuggestedPreampDb() }); break;
            case "setBypass": Edit(s => s with { Bypassed = Bool(m, "on") }); break;
            case "undo": _session.Undo(); break;
            case "redo": _session.Redo(); break;
            case "switchSlot": _session.SwitchSlot(); break;

            case "setGraphicResolution": SetGraphicResolution(Int(m, "n", 31)); break;
            case "setGraphicGain": SetGraphicGain(m); break;
            case "graphicReset": Edit(s => s with { GraphicGains = new double[s.GraphicResolution] }); break;
            case "graphicFromParametric": GraphicFromParametric(); break;

            case "importMeasurement": Pick(_dialogs.OpenMeasurement(), ImportMeasurement); break;
            case "clearMeasurement": _session.Measurement = null; break;
            case "autoFit": AutoFitBands(Int(m, "n", 8)); return;
            case "setTarget": SetTarget(m); break;
            case "importTarget": Pick(_dialogs.OpenMeasurement(), ImportTarget); break;
            case "importPreset": Pick(_dialogs.OpenPreset(), ImportPreset); break;
            case "exportPreset": ExportPreset(); return;

            case "devices": RefreshDevices(); return;
            case "setDevice": SetDevice(Str(m, "id")); break;
            case "openAudio": Pick(_dialogs.OpenAudio(), Play); break;
            case "play":
                if (_lastFile is not null) Play(_lastFile);
                else Pick(_dialogs.OpenAudio(), Play);
                break;
            case "stop": _player.Stop(); break;
            case "setLoop": _player.Loop = Bool(m, "on"); break;
            case "setScreen":
                string sc = Str(m, "name") ?? "";
                if (sc is "parametric" or "graphic" or "correction") _screen = sc;
                break;
            case "drop": Drop(dropped); break;

            default:
                Error("unknown message: " + type);
                return;
        }
        Changed();
    }

    // ---- parametric ----

    void SetBand(JsonElement m)
    {
        int i = Int(m, "index", -1);
        if (i < 0 || i >= EqEngine.MaxBands || !m.TryGetProperty("band", out var b)) return;
        bool live = Bool(m, "live");
        Edit(s =>
        {
            var p = s.Bands[i];
            if (Str(b, "type") is { } t && Enum.TryParse<FilterType>(t, out var ft)) p = p with { Type = ft };
            if (Str(b, "routing") is { } r && Enum.TryParse<ChannelRouting>(r, out var cr)) p = p with { Routing = cr };
            if (b.TryGetProperty("freq", out _)) p = p with { FrequencyHz = Num(b, "freq", p.FrequencyHz) };
            if (b.TryGetProperty("gain", out _)) p = p with { GainDb = Num(b, "gain", p.GainDb) };
            if (b.TryGetProperty("q", out _)) p = p with { Q = Num(b, "q", p.Q) };
            if (b.TryGetProperty("slope", out _))
            {
                int sl = Int(b, "slope", p.SlopeDbPerOct);
                if (Butterworth.IsValidSlope(sl)) p = p with { SlopeDbPerOct = sl };
            }
            if (b.TryGetProperty("enabled", out _)) p = p with { Enabled = Bool(b, "enabled") };
            if (b.TryGetProperty("bypassed", out _)) p = p with { Bypassed = Bool(b, "bypassed") };
            if (b.TryGetProperty("soloed", out _)) p = p with { Soloed = Bool(b, "soloed") };

            var bands = (BandParameters[])s.Bands.Clone();
            bands[i] = p.Clamped(_session.SampleRate);
            return s with { Bands = bands, BandCount = Math.Max(s.BandCount, i + 1) };
        }, !live);
    }

    void AddBand(JsonElement m)
    {
        var s0 = _session.Current;
        if (s0.BandCount >= EqEngine.MaxBands)
        {
            Error("all " + EqEngine.MaxBands + " bands are in use");
            return;
        }
        Edit(s =>
        {
            var bands = (BandParameters[])s.Bands.Clone();
            var p = Snapshot.DefaultBand(s.BandCount);
            if (m.TryGetProperty("freq", out _)) p = p with { FrequencyHz = Num(m, "freq", p.FrequencyHz) };
            if (m.TryGetProperty("gain", out _)) p = p with { GainDb = Num(m, "gain", 0.0) };
            bands[s.BandCount] = p.Clamped(_session.SampleRate);
            return s with { Bands = bands, BandCount = s.BandCount + 1 };
        });
    }

    void RemoveBand(int index)
    {
        if (index < 0 || index >= _session.Current.BandCount) return;
        Edit(s =>
        {
            var bands = (BandParameters[])s.Bands.Clone();
            for (int i = index; i < bands.Length - 1; i++) bands[i] = bands[i + 1];
            bands[^1] = Snapshot.DefaultBand(bands.Length - 1);
            return s with { Bands = bands, BandCount = s.BandCount - 1 };
        });
    }

    // ---- graphic ----

    void SetGraphicGain(JsonElement m)
    {
        int i = Int(m, "index", -1);
        if (i < 0 || i >= _session.Current.GraphicResolution) return;
        double g = Math.Round(Math.Clamp(Num(m, "gain", 0.0), -GraphicBands.RangeDb, GraphicBands.RangeDb), 1);
        Edit(s =>
        {
            var gains = (double[])s.GraphicGains.Clone();
            gains[i] = g;
            return s with { GraphicGains = gains };
        }, !Bool(m, "live"));
    }

    /// <summary>Changing resolution re-fits the curve the old bank made, so switching 31 to 10
    /// keeps the broad shape instead of zeroing every fader.</summary>
    void SetGraphicResolution(int n)
    {
        if (!GraphicBands.IsValid(n) || n == _session.Current.GraphicResolution) return;
        double[] gains = _session.GraphicActive
            ? GraphicFit.Match(_session.GraphicDb, n, _session.SampleRate)
            : new double[n];
        Edit(s => s with { GraphicResolution = n, GraphicGains = gains });
    }

    /// <summary>Moves the parametric shape onto the faders and clears the parametric bands, so
    /// the curve is not applied twice. One undo step brings both back.</summary>
    void GraphicFromParametric()
    {
        var s0 = _session.Current;
        double pre = s0.PreampDb;
        double[] gains = GraphicFit.Match(f => _session.ParametricDb(f) - pre + _session.GraphicDb(f),
                                          s0.GraphicResolution, _session.SampleRate);
        Edit(s => s with { GraphicGains = gains, BandCount = 0 });
    }

    // ---- correction ----

    bool _fitting;

    /// <summary>Fits the parametric bands to the measurement against the target. Runs off the UI
    /// thread - twenty bands take over a second - on inputs captured here, so the solver never
    /// reads live session state. Replaces the parametric bands in one undo step; an active
    /// graphic bank stays and the fit works around it.</summary>
    void AutoFitBands(int n)
    {
        if (_fitting) return;
        var measured = _session.Measurement?.Curve;
        if (measured is null)
        {
            Error("Import a measurement before fitting bands.");
            return;
        }

        var target = _session.Target;
        double[] grid = AutoFit.Grid();
        var graphic = new ResponseCurve(grid, grid.Select(_session.GraphicDb).ToArray());
        var options = new FitOptions { Bands = Math.Clamp(n, 1, EqEngine.MaxBands) };
        double fs = _session.SampleRate;

        _fitting = true;
        Notice($"Fitting {options.Bands} band{(options.Bands == 1 ? "" : "s")}...");
        Task.Run(() => AutoFit.Fit(measured, target.At, graphic.At, options, fs))
            .ContinueWith(t =>
            {
                _fitting = false;
                if (t.IsFaulted)
                {
                    Error("Fit failed: " + t.Exception!.GetBaseException().Message);
                    return;
                }

                var bands = t.Result.Bands;
                Edit(s =>
                {
                    var next = (BandParameters[])s.Bands.Clone();
                    for (int i = 0; i < bands.Length; i++) next[i] = bands[i];
                    return s with { Bands = next, BandCount = bands.Length };
                });
                Edit(s => s with { PreampDb = _session.SuggestedPreampDb() }, recordUndo: false);
                Changed();

                if (_session.Residual() is { } r && double.IsFinite(r.RmsDb))
                {
                    Notice($"Fitted {bands.Length} bands. Residual {r.RmsDb:0.00} dB RMS, worst {r.WorstDb:+0.0;-0.0} dB at {Hz(r.WorstHz)}.");
                }
            }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    static string Hz(double f) => f >= 1000.0 ? $"{f / 1000.0:0.0#} kHz" : $"{f:0} Hz";

    void ImportMeasurement(string path)
    {
        var info = ReadMeasurement(path);
        _session.Measurement = info;
        Notice("Imported " + info.File + " - " + info.Points + " points, " + info.Format);
    }

    static MeasurementInfo ReadMeasurement(string path)
    {
        var bytes = File.ReadAllBytes(path);
        if (bytes.Length > 8 * 1024 * 1024) throw new FormatException("file is larger than 8 MB");
        string text = System.Text.Encoding.UTF8.GetString(bytes);
        var parsed = MeasurementParser.Parse(text);
        string hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        return new MeasurementInfo(parsed.Curve, path, Path.GetFileName(path), parsed.Format,
                                   parsed.Points, File.GetLastWriteTime(path),
                                   hash[..4] + "…" + hash[^4..]);
    }

    void TryRestoreMeasurement(string? path)
    {
        if (path is null || !File.Exists(path)) return;
        try { _session.Measurement = ReadMeasurement(path); }
        catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException)
        {
            // The file changed into something unreadable since last session; start without it.
        }
    }

    void RestoreTarget(SavedSession s)
    {
        if (s.TargetKind == TargetKind.Tilt)
        {
            _session.Target = new TargetInfo(TargetKind.Tilt, Math.Clamp(s.TiltDbPerOctave, -3.0, 3.0), null, "");
        }
        else if (s.TargetKind == TargetKind.Imported && s.TargetPath is not null && File.Exists(s.TargetPath))
        {
            try { ImportTarget(s.TargetPath); }
            catch (Exception ex) when (ex is FormatException or IOException) { }
        }
    }

    void ImportTarget(string path)
    {
        var info = ReadMeasurement(path);
        _session.Target = new TargetInfo(TargetKind.Imported, 0.0, info.Curve, info.File) { Path = path };
    }

    void SetTarget(JsonElement m)
    {
        string kind = Str(m, "kind") ?? "Flat";
        _session.Target = kind switch
        {
            "Tilt" => new TargetInfo(TargetKind.Tilt, Math.Clamp(Num(m, "tilt", -0.8), -3.0, 3.0), null, ""),
            "Imported" when _session.Target.Curve is not null => _session.Target,
            _ => TargetInfo.Flat,
        };
    }

    void ImportPreset(string path)
    {
        var p = PresetParser.Parse(File.ReadAllText(path));
        if (p.Bands.Count == 0) throw new FormatException("no filters Kontur can represent in " + Path.GetFileName(path));
        Edit(s =>
        {
            var bands = (BandParameters[])s.Bands.Clone();
            for (int i = 0; i < bands.Length; i++)
            {
                bands[i] = i < p.Bands.Count ? p.Bands[i].Clamped(_session.SampleRate) : Snapshot.DefaultBand(i);
            }
            return s with { Bands = bands, BandCount = p.Bands.Count, PreampDb = Math.Clamp(p.PreampDb, -30.0, 12.0) };
        });
        Notice("Loaded " + p.Bands.Count + " bands from " + Path.GetFileName(path)
               + (p.Skipped > 0 ? " - " + p.Skipped + " filters skipped (no Kontur equivalent)" : ""));
    }

    void ExportPreset()
    {
        var path = _dialogs.SavePreset();
        if (path is null) return;
        var s = _session.Current;
        var graphic = new List<BandParameters>();
        for (int i = 0; i < s.GraphicResolution; i++) graphic.Add(GraphicBands.Band(s.GraphicResolution, i, s.GraphicGains[i]));
        File.WriteAllText(path, PresetWriter.Write(s.PreampDb, s.Bands, s.BandCount, graphic));
        Notice("Exported " + Path.GetFileName(path));
    }

    // ---- playback ----

    void Play(string path)
    {
        _player.Play(path, _deviceId);
        _lastFile = path;
        _session.SampleRate = _player.SampleRate;
        _player.Chain.Publish(_session.ToChainState());
        if (_player.Mode == StreamMode.Shared)
        {
            Notice("Playing in shared mode - Windows mixes and may resample. Exclusive was not available for "
                   + _player.SampleRate + " Hz on " + _player.DeviceName + ".");
        }
    }

    void SetDevice(string? id)
    {
        _deviceId = string.IsNullOrEmpty(id) ? null : id;
        if (_player.IsPlaying && _lastFile is not null) Play(_lastFile);
    }

    void Drop(IReadOnlyList<string> paths)
    {
        foreach (var path in paths)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext is ".wav" or ".flac" or ".mp3" or ".aif" or ".aiff" or ".m4a")
            {
                Play(path);
            }
            else if (ext == ".txt" && LooksLikePreset(path))
            {
                ImportPreset(path);
            }
            else if (ext is ".csv" or ".txt" or ".frd")
            {
                ImportMeasurement(path);
            }
            else
            {
                Error("Kontur does not read " + (ext.Length > 0 ? ext : "that") + " files");
            }
        }
    }

    static bool LooksLikePreset(string path)
    {
        foreach (var line in File.ReadLines(path).Take(200))
        {
            var l = line.TrimStart();
            if (l.StartsWith("Filter", StringComparison.OrdinalIgnoreCase) && l.Contains(" Fc ", StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    void RefreshDevices()
    {
        Task.Run(() =>
        {
            try
            {
                var list = Devices.Render(probeExclusive: true);
                return DeviceJson(list);
            }
            catch (Exception ex)
            {
                return JsonSerializer.Serialize(new { type = "error", message = "device scan failed: " + ex.Message });
            }
        }).ContinueWith(t => _post(t.Result), TaskScheduler.FromCurrentSynchronizationContext());
    }

    static string DeviceJson(IReadOnlyList<AudioDeviceInfo> list)
        => JsonSerializer.Serialize(new
        {
            type = "devices",
            devices = list.Select(d => new
            {
                id = d.Id,
                name = d.Name,
                isDefault = d.IsDefault,
                mixRate = d.MixSampleRate,
                exclusive = d.SupportedExclusive.Select(f => f.ToString()).ToArray(),
                best = d.BestExclusive?.ToString(),
            }).ToArray(),
        });

    // ---- outbound ----

    public void Tick()
    {
        if (!_player.IsPlaying) return;
        var (pin, pout) = _player.TakePeaks();
        _post(JsonSerializer.Serialize(new
        {
            type = "meters",
            inDb = Dbfs(pin),
            outDb = Dbfs(pout),
            position = Math.Round(_player.PositionSeconds, 2),
        }));
    }

    static double Dbfs(float peak) => peak <= 1e-6f ? -120.0 : Math.Round(20.0 * Math.Log10(peak), 1);

    void Edit(Func<Snapshot, Snapshot> change, bool recordUndo = true) => _session.Edit(change, recordUndo);

    void Changed()
    {
        _player.Chain.Publish(_session.ToChainState());
        Dirty = true;
        PostState();
    }

    void PostState() => _post(StateWriter.State(_session, _player, _deviceId, _screen));

    void Pick(string? path, Action<string> then)
    {
        if (path is not null) then(path);
    }

    void Error(string message) => _post(JsonSerializer.Serialize(new { type = "error", message }));

    void Notice(string message) => _post(JsonSerializer.Serialize(new { type = "notice", message }));

    public void Save()
    {
        var t = _session.Target;
        SessionStore.Save(new SavedSession(_session.Current, _session.Measurement?.Path, t.Kind,
                                           t.TiltDbPerOctave, t.Path, _deviceId, _lastFile, _player.Loop, _screen));
        Dirty = false;
    }

    public void Shutdown()
    {
        _player.Dispose();
        Save();
    }

    // ---- JSON helpers ----

    static string? Str(JsonElement e, string name)
        => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    static double Num(JsonElement e, string name, double fallback)
        => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out double d)
           && double.IsFinite(d) ? d : fallback;

    static int Int(JsonElement e, string name, int fallback)
        => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int i) ? i : fallback;

    static bool Bool(JsonElement e, string name)
        => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
}

public interface IHostDialogs
{
    string? OpenMeasurement();
    string? OpenPreset();
    string? OpenAudio();
    string? SavePreset();
}
