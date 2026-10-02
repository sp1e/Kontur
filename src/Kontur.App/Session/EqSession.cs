using Kontur.Audio;
using Kontur.Dsp;
using Kontur.Dsp.Measurement;

namespace Kontur.App.Session;

public enum TargetKind { Flat, Tilt, Imported }

public sealed record MeasurementInfo(ResponseCurve Curve, string Path, string File, string Format,
                                     int Points, DateTime Imported, string Hash);

public sealed record TargetInfo(TargetKind Kind, double TiltDbPerOctave, ResponseCurve? Curve, string File)
{
    public static TargetInfo Flat { get; } = new(TargetKind.Flat, 0.0, null, "");

    public string? Path { get; init; }

    public double At(double f) => Kind switch
    {
        TargetKind.Tilt => Correction.TiltDb(f, TiltDbPerOctave),
        TargetKind.Imported => Curve?.At(f) ?? double.NaN,
        _ => 0.0,
    };
}

/// <summary>The UI-thread model. Every edit replaces Current with a new Snapshot; the old one
/// goes on the undo stack. Two private engines mirror Current so the plot is computed by the
/// same filter code the audio thread runs - the drawn curve and the heard curve cannot drift.</summary>
public sealed class EqSession
{
    public const int GridPoints = 200;
    const int UndoDepth = 100;

    public static readonly double[] Grid = BuildGrid();

    readonly EqEngine _param = new();
    readonly EqEngine _graphic = new(EqChain.GraphicCapacity);
    readonly Stack<Snapshot> _undo = new();
    readonly Stack<Snapshot> _redo = new();
    readonly Snapshot?[] _ab = new Snapshot?[2];

    public EqSession(Snapshot? initial = null)
    {
        Current = initial ?? Snapshot.Empty();
        Mirror();
    }

    public Snapshot Current { get; private set; }

    public int ActiveSlot { get; private set; }

    public MeasurementInfo? Measurement { get; set; }

    public TargetInfo Target { get; set; } = TargetInfo.Flat;

    public double SampleRate
    {
        get => _param.SampleRate;
        set
        {
            if (value == _param.SampleRate) return;
            _param.SampleRate = value;
            _graphic.SampleRate = value;
        }
    }

    public bool CanUndo => _undo.Count > 0;

    public bool CanRedo => _redo.Count > 0;

    // ---- edits ----

    /// <summary>A drag is one undo step, however many moves it sends. Call at pointer-down.</summary>
    public void BeginGesture() => PushUndo();

    public void Edit(Func<Snapshot, Snapshot> change, bool recordUndo = true)
    {
        if (recordUndo) PushUndo();
        Current = change(Current);
        Mirror();
    }

    public bool Undo() => Step(_undo, _redo);

    public bool Redo() => Step(_redo, _undo);

    bool Step(Stack<Snapshot> from, Stack<Snapshot> to)
    {
        if (from.Count == 0) return false;
        to.Push(Current);
        Current = from.Pop();
        Mirror();
        return true;
    }

    void PushUndo()
    {
        _undo.Push(Current);
        _redo.Clear();
        if (_undo.Count > UndoDepth)
        {
            var keep = _undo.Take(UndoDepth).Reverse().ToArray();
            _undo.Clear();
            foreach (var s in keep) _undo.Push(s);
        }
    }

    /// <summary>A/B: the current state goes into the active slot and the other slot loads. An
    /// empty slot starts as a copy, so the first switch is silent rather than a jump to flat.</summary>
    public void SwitchSlot()
    {
        _ab[ActiveSlot] = Current;
        ActiveSlot = 1 - ActiveSlot;
        var next = _ab[ActiveSlot] ?? Current.Copy();
        PushUndo();
        Current = next;
        Mirror();
    }

    // ---- derived ----

    public ChainState ToChainState()
    {
        var s = Current;
        var graphic = new BandParameters[EqChain.GraphicCapacity];
        for (int i = 0; i < graphic.Length; i++)
        {
            graphic[i] = i < s.GraphicResolution
                ? GraphicBands.Band(s.GraphicResolution, i, s.GraphicGains[i])
                : BandParameters.Default() with { Enabled = false };
        }
        return new ChainState(s.Bands, s.BandCount, graphic, GraphicActive ? s.GraphicResolution : 0,
                              s.PreampDb, s.Bypassed);
    }

    /// <summary>An all-zero graphic bank is exactly unity, but skipping it saves 31 bells per
    /// sample.</summary>
    public bool GraphicActive => Current.GraphicGains.Any(g => g != 0.0);

    public double ParametricDb(double f) => _param.MagnitudeDb(f);

    public double GraphicDb(double f) => GraphicActive ? _graphic.MagnitudeDb(f) : 0.0;

    /// <summary>What the listener gets, preamp included. Bypass is flat by definition.</summary>
    public double CompositeDb(double f) => Current.Bypassed ? 0.0 : ParametricDb(f) + GraphicDb(f);

    /// <summary>One band alone, no preamp - for the faint per-band curves.</summary>
    public double BandDb(int index, double f)
    {
        var p = Current.Bands[index];
        if (!p.Enabled || p.Bypassed) return 0.0;
        return BandCurve.Db(p, f, SampleRate);
    }

    /// <summary>The preamp that keeps the composite at or below 0 dB, on the same 512-point
    /// sweep the engine uses.</summary>
    public double SuggestedPreampDb()
    {
        double peak = double.NegativeInfinity;
        for (int i = 0; i < 512; i++)
        {
            double f = 20.0 * Math.Pow(1000.0, i / 511.0);
            double db = CompositeDb(f) - Current.PreampDb;
            if (db > peak) peak = db;
        }
        // Round toward more headroom: rounding to nearest left a 5.03 dB peak at +0.03 dB.
        return peak <= 0.0 ? 0.0 : -Math.Ceiling(peak * 10.0 - 1e-9) / 10.0;
    }

    public double PeakDb()
    {
        double peak = double.NegativeInfinity;
        foreach (double f in Grid) peak = Math.Max(peak, CompositeDb(f));
        return peak;
    }

    public ResidualStats? Residual()
    {
        if (Measurement is null) return null;
        return Correction.Residual(Measurement.Curve, Target.At, CompositeDb);
    }

    public double MeasurementOffset()
        => Measurement is null ? 0.0 : Correction.AlignmentOffset(Measurement.Curve, Target.At, CompositeDb);

    void Mirror()
    {
        var s = Current;
        _param.PreampDb = s.PreampDb;
        _param.BandCount = s.BandCount;
        for (int i = 0; i < EqEngine.MaxBands; i++) _param.SetBand(i, s.Bands[i]);

        _graphic.BandCount = s.GraphicResolution;
        for (int i = 0; i < s.GraphicResolution; i++)
        {
            _graphic.SetBand(i, GraphicBands.Band(s.GraphicResolution, i, s.GraphicGains[i]));
        }
    }

    static double[] BuildGrid()
    {
        var g = new double[GridPoints];
        for (int i = 0; i < GridPoints; i++) g[i] = 20.0 * Math.Pow(1000.0, i / (double)(GridPoints - 1));
        return g;
    }
}

/// <summary>Single-band response through the real section code, solo ignored.</summary>
static class BandCurve
{
    [ThreadStatic] static EqEngine? _one;

    public static double Db(BandParameters p, double f, double fs)
    {
        var e = _one ??= new EqEngine(1);
        if (e.SampleRate != fs) e.SampleRate = fs;
        e.BandCount = 1;
        var want = (p with { Soloed = false }).Clamped(fs);
        if (!e.GetBand(0).Equals(want)) e.SetBand(0, want);
        return e.MagnitudeDb(f);
    }
}
