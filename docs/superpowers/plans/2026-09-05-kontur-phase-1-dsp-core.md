# Kontur Phase 1 — DSP Core Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A provably correct, allocation-free parametric EQ engine in C# with a golden-vector conformance suite and an offline WAV-to-WAV proof, with no audio hardware involved.

**Architecture:** `Kontur.Dsp` is a dependency-free, allocation-free library in a portable subset of C# (structs, `Span<T>`, `double`, no LINQ, no async). Filters are TPT state-variable sections (Simper); every filter type's magnitude response is validated against an independently-derived RBJ cookbook biquad. A separate offline tool proves the engine on real audio.

**Tech Stack:** .NET 9 (SDK 9.0.315, portable), xunit, no third-party runtime dependencies.

**Spec:** `docs/superpowers/specs/2026-08-29-kontur-eq-design.md`

## Global Constraints

- **Target framework:** `net9.0`. Nullable enabled. `ImplicitUsings` disabled. `TreatWarningsAsErrors` true.
- **The SDK is invoked by absolute path:** `%USERPROFILE%\Claude\tools\dotnet\dotnet.exe`. **Never set `DOTNET_ROOT`** — doing so previously broke every system .NET application on this machine.
- **`Kontur.Dsp` has zero package references and zero project references.** No LINQ, no `async`, no exceptions on the process path.
- **No allocation on the process path.** Asserted by test, not by inspection.
- **All DSP arithmetic is `double`.** Conversion to float happens at the I/O boundary only.
- **Golden-vector tolerance:** ±0.01 dB from 20 Hz to 0.45·fs. Probe points where either response falls below **−80 dB (linear 1e-4)** are skipped — nulls are infinitely deep and a dB comparison there is a floating-point artefact. Measured worst-case agreement during design was **1.34e-07 dB**; if a cell needs a relaxed tolerance, the implementation is wrong, not the tolerance.
- **Bandpass uses `m1 = k`, never `m1 = 1`.** `m1 = 1` is the constant-skirt-gain output whose peak gain equals Q — a 32 dB level jump at Q = 40.
- Commit after every task. Conventional-commit subject lines.

---

## Interface contract

Every task writes against these exact signatures.

```csharp
namespace Kontur.Dsp;

public enum FilterType { Bell, LowShelf, HighShelf, LowCut, HighCut, Notch, BandPass, Tilt, AllPass }
public enum ChannelRouting { Stereo, Left, Right, Mid, Side }

public readonly record struct BandParameters(
    FilterType Type, double FrequencyHz, double GainDb, double Q,
    int SlopeDbPerOct, ChannelRouting Routing, bool Enabled, bool Bypassed, bool Soloed);

public readonly struct SvfCoefficients
{
    public readonly double G, K, M0, M1, M2;
    public static SvfCoefficients For(FilterType type, double freqHz, double gainDb, double q, double sampleRate);
    public void ToBiquad(out double b0, out double b1, out double b2, out double a1, out double a2);
    public double MagnitudeLinear(double freqHz, double sampleRate);
    public double MagnitudeDb(double freqHz, double sampleRate);
}

public struct SvfSection
{
    public void Reset();
    public double Process(in SvfCoefficients c, double x);
}

public static class Butterworth
{
    public const int MaxSections = 8;
    public static bool IsValidSlope(int slopeDbPerOct);
    public static int Order(int slopeDbPerOct);
    public static bool HasFirstOrderSection(int slopeDbPerOct);
    public static int BiquadSectionCount(int slopeDbPerOct);
    public static void FillQ(Span<double> destination, int slopeDbPerOct);
}

public sealed class EqBand
{
    public void SetParameters(in BandParameters p, double sampleRate);
    public void Reset();
    public double ProcessSample(double x, int channel);   // channel 0 = left, 1 = right
    public double MagnitudeDb(double freqHz);
    public bool IsActive { get; }
    public ChannelRouting Routing { get; }
    public BandParameters Parameters { get; }
}

public sealed class EqEngine
{
    public const int MaxBands = 20;
    public double SampleRate { get; set; }
    public int BandCount { get; set; }
    public double PreampDb { get; set; }
    public bool Bypassed { get; set; }
    public void SetBand(int index, in BandParameters p);
    public BandParameters GetBand(int index);
    public void Reset();
    public void ProcessBlock(Span<double> left, Span<double> right);
    public double MagnitudeDb(double freqHz);
    public double AutoPreampDb();
}
```

**`EqBand.ProcessSample` takes a channel index deliberately.** A stereo-routed band filters both
channels, and they must not share integrator state — sharing it leaks one channel into the other.
Each band therefore owns two section arrays.

---

## Verified constants

Measured during design, before any C# existed. Use verbatim.

**SVF to biquad** (validated against RBJ to 1.34e-07 dB over 4 992 configurations):

```
A  = m0
B  = (m0*k + m1) * g
C  = (m0 + m2) * g * g
d0 = 1 + k*g + g*g
b0 = (A + B + C) / d0        a1 = (2*g*g - 2) / d0
b1 = (2*C - 2*A) / d0        a2 = (1 - k*g + g*g) / d0
b2 = (A - B + C) / d0
```

**Coefficients per type**, `A = 10^(gainDb/40)`, `g0 = tan(pi*f0/fs)`:

| Type | g | k | m0 | m1 | m2 |
|---|---|---|---|---|---|
| LowCut (highpass) | g0 | 1/Q | 1 | −k | −1 |
| HighCut (lowpass) | g0 | 1/Q | 0 | 0 | 1 |
| BandPass | g0 | 1/Q | 0 | **k** | 0 |
| Notch | g0 | 1/Q | 1 | −k | 0 |
| AllPass | g0 | 1/Q | 1 | −2k | 0 |
| Bell | g0 | 1/(Q·A) | 1 | k·(A²−1) | 0 |
| LowShelf | g0/√A | 1/Q | 1 | k·(A−1) | A²−1 |
| HighShelf | g0·√A | 1/Q | A² | k·(1−A)·A | 1−A² |

**Butterworth section Q** for order `n`: `Q_i = 1 / (2·cos((2i+1)·pi/(2n)))`, `i = 0 .. floor(n/2)−1`.
Check values: n=2 → {0.70711}; n=4 → {0.54120, 1.30656}; n=8 → {0.50980, 0.60134, 0.89998, 2.56292}.

**Tilt** is composed: LowShelf at `f0` gain `−g/2`, plus HighShelf at `f0` gain `+g/2`, shared Q.

---

## Task 1: Solution skeleton and core types

**Files:** Create `Kontur.sln`, `src/Kontur.Dsp/Kontur.Dsp.csproj`, `tests/Kontur.Dsp.Tests/Kontur.Dsp.Tests.csproj`, `src/Kontur.Dsp/FilterType.cs`, `src/Kontur.Dsp/ChannelRouting.cs`, `src/Kontur.Dsp/BandParameters.cs`. Test: `tests/Kontur.Dsp.Tests/CoreTypeTests.cs`.

**Interfaces:** Consumes nothing. Produces `FilterType`, `ChannelRouting`, `BandParameters`.

- [ ] **Step 1: Create solution and projects**

```powershell
$dn = "$env:USERPROFILE\Claude\tools\dotnet\dotnet.exe"
& $dn new sln -n Kontur
& $dn new classlib -n Kontur.Dsp -o src/Kontur.Dsp --framework net9.0
& $dn new xunit -n Kontur.Dsp.Tests -o tests/Kontur.Dsp.Tests --framework net9.0
& $dn sln add src/Kontur.Dsp/Kontur.Dsp.csproj tests/Kontur.Dsp.Tests/Kontur.Dsp.Tests.csproj
& $dn add tests/Kontur.Dsp.Tests/Kontur.Dsp.Tests.csproj reference src/Kontur.Dsp/Kontur.Dsp.csproj
Remove-Item src/Kontur.Dsp/Class1.cs, tests/Kontur.Dsp.Tests/UnitTest1.cs -ErrorAction SilentlyContinue
```

- [ ] **Step 2: Set project properties**

In `src/Kontur.Dsp/Kontur.Dsp.csproj` `<PropertyGroup>`:

```xml
<TargetFramework>net9.0</TargetFramework>
<Nullable>enable</Nullable>
<ImplicitUsings>disable</ImplicitUsings>
<TreatWarningsAsErrors>true</TreatWarningsAsErrors>
```

`ImplicitUsings` is off deliberately: the portability rule means every `using` stays visible.

- [ ] **Step 3: Write the core types**

`src/Kontur.Dsp/FilterType.cs`:

```csharp
namespace Kontur.Dsp;

/// <summary>Band shapes. LowCut is a highpass and HighCut a lowpass — the names are the
/// musical ones the UI uses. Tilt is composed from two shelves, not a primitive.</summary>
public enum FilterType
{
    Bell, LowShelf, HighShelf, LowCut, HighCut, Notch, BandPass, Tilt, AllPass,
}
```

`src/Kontur.Dsp/ChannelRouting.cs`:

```csharp
namespace Kontur.Dsp;

public enum ChannelRouting { Stereo, Left, Right, Mid, Side }
```

`src/Kontur.Dsp/BandParameters.cs`:

```csharp
namespace Kontur.Dsp;

/// <summary>One band's settings. Immutable: the audio thread reads a snapshot, never a
/// mutable object.</summary>
public readonly record struct BandParameters(
    FilterType Type,
    double FrequencyHz,
    double GainDb,
    double Q,
    int SlopeDbPerOct,
    ChannelRouting Routing,
    bool Enabled,
    bool Bypassed,
    bool Soloed)
{
    public const double MinFrequencyHz = 10.0;
    public const double MaxFrequencyHz = 24000.0;
    public const double MinGainDb = -30.0;
    public const double MaxGainDb = 30.0;
    public const double MinQ = 0.025;
    public const double MaxQ = 40.0;

    public static BandParameters Default(double frequencyHz = 1000.0) => new(
        FilterType.Bell, frequencyHz, 0.0, 0.707, 12,
        ChannelRouting.Stereo, Enabled: true, Bypassed: false, Soloed: false);

    /// <summary>Clamps every continuous field into range. Called before the audio thread ever
    /// sees the value, so the process path never validates.</summary>
    public BandParameters Clamped(double sampleRate)
    {
        double nyquistLimit = sampleRate * 0.495;
        double maxF = MaxFrequencyHz < nyquistLimit ? MaxFrequencyHz : nyquistLimit;
        double f = FrequencyHz < MinFrequencyHz ? MinFrequencyHz : (FrequencyHz > maxF ? maxF : FrequencyHz);
        double g = GainDb < MinGainDb ? MinGainDb : (GainDb > MaxGainDb ? MaxGainDb : GainDb);
        double q = Q < MinQ ? MinQ : (Q > MaxQ ? MaxQ : Q);
        return this with { FrequencyHz = f, GainDb = g, Q = q };
    }
}
```

- [ ] **Step 4: Write the test**

`tests/Kontur.Dsp.Tests/CoreTypeTests.cs`:

```csharp
using Kontur.Dsp;
using Xunit;

namespace Kontur.Dsp.Tests;

public class CoreTypeTests
{
    [Fact]
    public void Default_IsNeutralBell()
    {
        var p = BandParameters.Default();
        Assert.Equal(FilterType.Bell, p.Type);
        Assert.Equal(1000.0, p.FrequencyHz);
        Assert.Equal(0.0, p.GainDb);
        Assert.True(p.Enabled);
        Assert.False(p.Bypassed);
    }

    [Theory]
    [InlineData(5.0, 10.0)]
    [InlineData(1000.0, 1000.0)]
    [InlineData(30000.0, 23760.0)]
    public void Clamped_ConstrainsFrequency(double input, double expected)
    {
        var p = BandParameters.Default() with { FrequencyHz = input };
        Assert.Equal(expected, p.Clamped(48000.0).FrequencyHz, 6);
    }

    [Fact]
    public void Clamped_ConstrainsGainAndQ()
    {
        var p = BandParameters.Default() with { GainDb = 99.0, Q = 500.0 };
        var c = p.Clamped(48000.0);
        Assert.Equal(BandParameters.MaxGainDb, c.GainDb);
        Assert.Equal(BandParameters.MaxQ, c.Q);
    }
}
```

- [ ] **Step 5: Run** — `& "$env:USERPROFILE\Claude\tools\dotnet\dotnet.exe" test --nologo`. Expected: 5 passed.

- [ ] **Step 6: Commit** — `git add -A && git commit -m "feat(dsp): add solution skeleton and core band types"`

---

## Task 2: The RBJ analytic reference

The oracle must exist and be trusted before anything is measured against it. Its self-tests assert facts true by each filter's definition, so a mistake in the oracle cannot hide.

**Files:** Create `tests/Kontur.Dsp.Tests/Reference/RbjBiquad.cs`, `tests/Kontur.Dsp.Tests/Reference/BiquadResponse.cs`. Test: `tests/Kontur.Dsp.Tests/Reference/ReferenceSelfTests.cs`.

**Interfaces:** Consumes `FilterType`. Produces `Biquad`, `RbjBiquad.For(...)`, `BiquadResponse.MagnitudeLinear/MagnitudeDb`, `BiquadResponse.NullFloorLinear`.

- [ ] **Step 1: Write the reference**

`tests/Kontur.Dsp.Tests/Reference/RbjBiquad.cs`:

```csharp
using System;
using Kontur.Dsp;

namespace Kontur.Dsp.Tests.Reference;

public readonly record struct Biquad(double B0, double B1, double B2, double A1, double A2);

/// <summary>Audio EQ Cookbook (Robert Bristow-Johnson) biquads, normalised by a0. This is the
/// independent oracle: it shares no code with the SVF under test.</summary>
public static class RbjBiquad
{
    public static Biquad For(FilterType type, double f0, double gainDb, double q, double fs)
    {
        double a = Math.Pow(10.0, gainDb / 40.0);
        double w = 2.0 * Math.PI * f0 / fs;
        double c = Math.Cos(w);
        double alpha = Math.Sin(w) / (2.0 * q);
        double b0, b1, b2, a0, a1, a2;

        switch (type)
        {
            case FilterType.HighCut:
                b0 = (1 - c) / 2; b1 = 1 - c; b2 = (1 - c) / 2;
                a0 = 1 + alpha; a1 = -2 * c; a2 = 1 - alpha; break;
            case FilterType.LowCut:
                b0 = (1 + c) / 2; b1 = -(1 + c); b2 = (1 + c) / 2;
                a0 = 1 + alpha; a1 = -2 * c; a2 = 1 - alpha; break;
            case FilterType.BandPass:
                b0 = alpha; b1 = 0.0; b2 = -alpha;
                a0 = 1 + alpha; a1 = -2 * c; a2 = 1 - alpha; break;
            case FilterType.Notch:
                b0 = 1.0; b1 = -2 * c; b2 = 1.0;
                a0 = 1 + alpha; a1 = -2 * c; a2 = 1 - alpha; break;
            case FilterType.AllPass:
                b0 = 1 - alpha; b1 = -2 * c; b2 = 1 + alpha;
                a0 = 1 + alpha; a1 = -2 * c; a2 = 1 - alpha; break;
            case FilterType.Bell:
                b0 = 1 + alpha * a; b1 = -2 * c; b2 = 1 - alpha * a;
                a0 = 1 + alpha / a; a1 = -2 * c; a2 = 1 - alpha / a; break;
            case FilterType.LowShelf:
            {
                double sa = 2.0 * Math.Sqrt(a) * alpha;
                b0 = a * ((a + 1) - (a - 1) * c + sa);
                b1 = 2 * a * ((a - 1) - (a + 1) * c);
                b2 = a * ((a + 1) - (a - 1) * c - sa);
                a0 = (a + 1) + (a - 1) * c + sa;
                a1 = -2 * ((a - 1) + (a + 1) * c);
                a2 = (a + 1) + (a - 1) * c - sa; break;
            }
            case FilterType.HighShelf:
            {
                double sa = 2.0 * Math.Sqrt(a) * alpha;
                b0 = a * ((a + 1) + (a - 1) * c + sa);
                b1 = -2 * a * ((a - 1) + (a + 1) * c);
                b2 = a * ((a + 1) + (a - 1) * c - sa);
                a0 = (a + 1) - (a - 1) * c + sa;
                a1 = 2 * ((a - 1) - (a + 1) * c);
                a2 = (a + 1) - (a - 1) * c - sa; break;
            }
            default:
                throw new ArgumentOutOfRangeException(nameof(type), type,
                    "Tilt is composed from two shelves and has no single RBJ form.");
        }
        return new Biquad(b0 / a0, b1 / a0, b2 / a0, a1 / a0, a2 / a0);
    }
}
```

`tests/Kontur.Dsp.Tests/Reference/BiquadResponse.cs`:

```csharp
using System;

namespace Kontur.Dsp.Tests.Reference;

public static class BiquadResponse
{
    /// <summary>Below this linear magnitude a dB comparison is meaningless: notch centres and
    /// bandpass nulls are infinitely deep, so any difference there is a floating-point artefact.</summary>
    public const double NullFloorLinear = 1e-4;

    public static double MagnitudeLinear(in Biquad q, double f, double fs)
    {
        double w = 2.0 * Math.PI * f / fs;
        double cw = Math.Cos(w), sw = Math.Sin(w);
        double c2 = Math.Cos(2 * w), s2 = Math.Sin(2 * w);
        double nr = q.B0 + q.B1 * cw + q.B2 * c2;
        double ni = -(q.B1 * sw + q.B2 * s2);
        double dr = 1.0 + q.A1 * cw + q.A2 * c2;
        double di = -(q.A1 * sw + q.A2 * s2);
        double dd = dr * dr + di * di;
        if (dd <= 0.0) return 0.0;
        return Math.Sqrt((nr * nr + ni * ni) / dd);
    }

    public static double MagnitudeDb(in Biquad q, double f, double fs)
    {
        double m = MagnitudeLinear(q, f, fs);
        return m > 0.0 ? 20.0 * Math.Log10(m) : double.NegativeInfinity;
    }
}
```

- [ ] **Step 2: Write the self-tests**

`tests/Kontur.Dsp.Tests/Reference/ReferenceSelfTests.cs`:

```csharp
using Kontur.Dsp;
using Xunit;

namespace Kontur.Dsp.Tests.Reference;

public class ReferenceSelfTests
{
    const double Fs = 48000.0;

    [Theory]
    [InlineData(6.0)]
    [InlineData(12.0)]
    [InlineData(-12.0)]
    public void Bell_HitsExactGainAtCentre(double gainDb)
    {
        var q = RbjBiquad.For(FilterType.Bell, 1000.0, gainDb, 2.0, Fs);
        Assert.Equal(gainDb, BiquadResponse.MagnitudeDb(q, 1000.0, Fs), 6);
    }

    [Theory]
    [InlineData(6.0)]
    [InlineData(-12.0)]
    public void Shelves_HitHalfGainAtCorner(double gainDb)
    {
        var lo = RbjBiquad.For(FilterType.LowShelf, 200.0, gainDb, 0.707, Fs);
        var hi = RbjBiquad.For(FilterType.HighShelf, 6000.0, gainDb, 0.707, Fs);
        Assert.Equal(gainDb / 2.0, BiquadResponse.MagnitudeDb(lo, 200.0, Fs), 6);
        Assert.Equal(gainDb / 2.0, BiquadResponse.MagnitudeDb(hi, 6000.0, Fs), 6);
    }

    [Fact]
    public void Cuts_AreMinus3dBAtCornerWithButterworthQ()
    {
        var lc = RbjBiquad.For(FilterType.LowCut, 100.0, 0.0, 0.70710678, Fs);
        var hc = RbjBiquad.For(FilterType.HighCut, 8000.0, 0.0, 0.70710678, Fs);
        Assert.Equal(-3.0103, BiquadResponse.MagnitudeDb(lc, 100.0, Fs), 3);
        Assert.Equal(-3.0103, BiquadResponse.MagnitudeDb(hc, 8000.0, Fs), 3);
    }

    [Fact]
    public void BandPass_IsUnityAtCentreForEveryQ()
    {
        foreach (double q in new[] { 0.707, 1.4, 4.0, 16.0, 40.0 })
        {
            var b = RbjBiquad.For(FilterType.BandPass, 1000.0, 0.0, q, Fs);
            Assert.Equal(0.0, BiquadResponse.MagnitudeDb(b, 1000.0, Fs), 6);
        }
    }

    [Fact]
    public void AllPass_IsUnityEverywhere()
    {
        var ap = RbjBiquad.For(FilterType.AllPass, 1000.0, 0.0, 2.0, Fs);
        foreach (double f in new[] { 20.0, 200.0, 1000.0, 5000.0, 18000.0 })
            Assert.Equal(0.0, BiquadResponse.MagnitudeDb(ap, f, Fs), 6);
    }

    [Fact]
    public void Notch_FallsBelowTheNullFloorAtCentre()
    {
        var n = RbjBiquad.For(FilterType.Notch, 1000.0, 0.0, 4.0, Fs);
        Assert.True(BiquadResponse.MagnitudeLinear(n, 1000.0, Fs) < BiquadResponse.NullFloorLinear);
    }

    [Fact]
    public void ZeroGain_IsUnityForGainedTypes()
    {
        foreach (var t in new[] { FilterType.Bell, FilterType.LowShelf, FilterType.HighShelf })
        {
            var q = RbjBiquad.For(t, 1000.0, 0.0, 1.0, Fs);
            foreach (double f in new[] { 50.0, 1000.0, 15000.0 })
                Assert.Equal(0.0, BiquadResponse.MagnitudeDb(q, f, Fs), 9);
        }
    }
}
```

- [ ] **Step 3: Run** — expected all pass. A failure here means the oracle is wrong; fix it before proceeding, because every later task trusts it.

- [ ] **Step 4: Commit** — `git commit -m "test(dsp): add RBJ cookbook analytic reference with self-tests"`

---

## Task 3: SvfCoefficients and the golden-vector suite

The highest-risk task: it validates the coefficient formulas the whole engine rests on.

**Files:** Create `src/Kontur.Dsp/SvfCoefficients.cs`. Test: `tests/Kontur.Dsp.Tests/GoldenVectorTests.cs`.

**Interfaces:** Consumes `FilterType`, `RbjBiquad`, `BiquadResponse`. Produces `SvfCoefficients`.

- [ ] **Step 1: Write the coefficients**

`src/Kontur.Dsp/SvfCoefficients.cs`:

```csharp
using System;

namespace Kontur.Dsp;

/// <summary>Topology-preserving-transform state-variable filter coefficients (Simper). Chosen
/// over RBJ transposed-direct-form-II because the coefficients stay well behaved under
/// continuous modulation, which is what dragging a node in the UI does.</summary>
public readonly struct SvfCoefficients
{
    public readonly double G, K, M0, M1, M2;

    public SvfCoefficients(double g, double k, double m0, double m1, double m2)
    {
        G = g; K = k; M0 = m0; M1 = m1; M2 = m2;
    }

    /// <summary>Identity: passes signal through unchanged.</summary>
    public static SvfCoefficients Unity => new(0.0, 1.0, 1.0, 0.0, 0.0);

    public static SvfCoefficients For(FilterType type, double freqHz, double gainDb, double q, double sampleRate)
    {
        double a = Math.Pow(10.0, gainDb / 40.0);
        double g0 = Math.Tan(Math.PI * freqHz / sampleRate);
        double k = 1.0 / q;

        switch (type)
        {
            case FilterType.LowCut:   return new(g0, k, 1.0, -k, -1.0);
            case FilterType.HighCut:  return new(g0, k, 0.0, 0.0, 1.0);
            // m1 = k, not 1. m1 = 1 is the constant-skirt-gain output whose peak gain is Q:
            // at Q = 40 that is a 32 dB level jump from a filter that should be unity.
            case FilterType.BandPass: return new(g0, k, 0.0, k, 0.0);
            case FilterType.Notch:    return new(g0, k, 1.0, -k, 0.0);
            case FilterType.AllPass:  return new(g0, k, 1.0, -2.0 * k, 0.0);
            case FilterType.Bell:
            {
                double kb = 1.0 / (q * a);
                return new(g0, kb, 1.0, kb * (a * a - 1.0), 0.0);
            }
            case FilterType.LowShelf:
                return new(g0 / Math.Sqrt(a), k, 1.0, k * (a - 1.0), a * a - 1.0);
            case FilterType.HighShelf:
                return new(g0 * Math.Sqrt(a), k, a * a, k * (1.0 - a) * a, 1.0 - a * a);
            default:
                throw new ArgumentOutOfRangeException(nameof(type), type,
                    "Tilt and cut slopes are composed from primitives; see EqBand.");
        }
    }

    /// <summary>Equivalent biquad, by bilinear transform of the SVF's analog prototype.
    /// Validated against the RBJ cookbook to 1.34e-07 dB over 4992 configurations.</summary>
    public void ToBiquad(out double b0, out double b1, out double b2, out double a1, out double a2)
    {
        double a = M0;
        double b = (M0 * K + M1) * G;
        double c = (M0 + M2) * G * G;
        double d0 = 1.0 + K * G + G * G;
        b0 = (a + b + c) / d0;
        b1 = (2.0 * c - 2.0 * a) / d0;
        b2 = (a - b + c) / d0;
        a1 = (2.0 * G * G - 2.0) / d0;
        a2 = (1.0 - K * G + G * G) / d0;
    }

    public double MagnitudeLinear(double freqHz, double sampleRate)
    {
        ToBiquad(out double b0, out double b1, out double b2, out double a1, out double a2);
        double w = 2.0 * Math.PI * freqHz / sampleRate;
        double cw = Math.Cos(w), sw = Math.Sin(w);
        double c2 = Math.Cos(2 * w), s2 = Math.Sin(2 * w);
        double nr = b0 + b1 * cw + b2 * c2;
        double ni = -(b1 * sw + b2 * s2);
        double dr = 1.0 + a1 * cw + a2 * c2;
        double di = -(a1 * sw + a2 * s2);
        double dd = dr * dr + di * di;
        if (dd <= 0.0) return 0.0;
        return Math.Sqrt((nr * nr + ni * ni) / dd);
    }

    public double MagnitudeDb(double freqHz, double sampleRate)
    {
        double m = MagnitudeLinear(freqHz, sampleRate);
        return m > 0.0 ? 20.0 * Math.Log10(m) : double.NegativeInfinity;
    }
}
```

- [ ] **Step 2: Write the golden-vector suite**

`tests/Kontur.Dsp.Tests/GoldenVectorTests.cs`:

```csharp
using System;
using System.Collections.Generic;
using Kontur.Dsp;
using Kontur.Dsp.Tests.Reference;
using Xunit;

namespace Kontur.Dsp.Tests;

/// <summary>Every primitive's magnitude response against the independently-derived RBJ
/// cookbook, across the spec's grid. This is the test that catches a wrong coefficient formula
/// before it ever reaches audio.</summary>
public class GoldenVectorTests
{
    static readonly double[] F0 = { 20, 50, 100, 500, 1000, 5000, 10000, 18000 };
    static readonly double[] Gains = { -24, -12, -6, 0, 6, 12, 24 };
    static readonly double[] Qs = { 0.3, 0.707, 1.4, 4, 16, 40 };
    static readonly double[] Rates = { 44100, 48000, 96000, 192000 };

    const double TolInBand = 0.01;

    public static IEnumerable<object[]> GainedTypes()
    {
        yield return new object[] { FilterType.Bell };
        yield return new object[] { FilterType.LowShelf };
        yield return new object[] { FilterType.HighShelf };
    }

    public static IEnumerable<object[]> UngainedTypes()
    {
        yield return new object[] { FilterType.LowCut };
        yield return new object[] { FilterType.HighCut };
        yield return new object[] { FilterType.BandPass };
        yield return new object[] { FilterType.Notch };
        yield return new object[] { FilterType.AllPass };
    }

    [Theory]
    [MemberData(nameof(GainedTypes))]
    public void GainedType_MatchesReference(FilterType type) => SweepType(type, Gains);

    [Theory]
    [MemberData(nameof(UngainedTypes))]
    public void UngainedType_MatchesReference(FilterType type) => SweepType(type, new[] { 0.0 });

    static void SweepType(FilterType type, double[] gains)
    {
        double worst = 0.0;
        string worstCell = "none";

        foreach (double fs in Rates)
        foreach (double f0 in F0)
        {
            if (f0 >= fs * 0.49) continue;
            foreach (double gain in gains)
            foreach (double q in Qs)
            {
                var svf = SvfCoefficients.For(type, f0, gain, q, fs);
                var rbj = RbjBiquad.For(type, f0, gain, q, fs);

                for (int i = 0; i < 200; i++)
                {
                    double probe = 20.0 * Math.Pow(fs * 0.45 / 20.0, i / 199.0);
                    double lSvf = svf.MagnitudeLinear(probe, fs);
                    double lRbj = BiquadResponse.MagnitudeLinear(rbj, probe, fs);

                    // Nulls are infinitely deep; a dB difference there is an artefact.
                    if (lSvf < BiquadResponse.NullFloorLinear ||
                        lRbj < BiquadResponse.NullFloorLinear) continue;

                    double diff = Math.Abs(20 * Math.Log10(lSvf) - 20 * Math.Log10(lRbj));
                    if (diff > worst)
                    {
                        worst = diff;
                        worstCell = $"fs={fs} f0={f0} gain={gain} Q={q} probe={probe:F1}Hz";
                    }
                }
            }
        }

        Assert.True(worst <= TolInBand,
            $"{type}: worst deviation {worst:E3} dB exceeds {TolInBand} dB at {worstCell}. " +
            "Measured headroom during design was 1.34e-07 dB, so this indicates an " +
            "implementation error, not a tolerance that needs widening.");
    }

    [Fact]
    public void BandPass_PeakIsUnityNotQ()
    {
        // The defect this guards: m1 = 1 gives peak gain = Q, a 32 dB jump at Q = 40.
        foreach (double q in Qs)
        {
            var c = SvfCoefficients.For(FilterType.BandPass, 1000.0, 0.0, q, 48000.0);
            Assert.Equal(0.0, c.MagnitudeDb(1000.0, 48000.0), 6);
        }
    }

    [Fact]
    public void ZeroGain_IsExactlyUnity()
    {
        foreach (var t in new[] { FilterType.Bell, FilterType.LowShelf, FilterType.HighShelf })
        {
            var c = SvfCoefficients.For(t, 1000.0, 0.0, 1.0, 48000.0);
            foreach (double f in new[] { 20.0, 1000.0, 20000.0 })
                Assert.Equal(0.0, c.MagnitudeDb(f, 48000.0), 9);
        }
    }
}
```

- [ ] **Step 3: Run** — expected all pass.

- [ ] **Step 4: Commit** — `git commit -m "feat(dsp): add SVF coefficients with golden-vector conformance suite"`

---

## Task 4: SvfSection — the running filter

Task 3 validated the formulas. This validates the per-sample code that runs them.

**Files:** Create `src/Kontur.Dsp/SvfSection.cs`. Test: `tests/Kontur.Dsp.Tests/SectionConformanceTests.cs`.

**Interfaces:** Consumes `SvfCoefficients`. Produces `SvfSection`.

- [ ] **Step 1: Write the section**

`src/Kontur.Dsp/SvfSection.cs`:

```csharp
namespace Kontur.Dsp;

/// <summary>One second-order TPT state-variable section. A mutable struct holding only its two
/// integrator states, so a band's sections live inline in an array with no indirection and no
/// allocation.</summary>
public struct SvfSection
{
    double _ic1eq;
    double _ic2eq;

    public void Reset()
    {
        _ic1eq = 0.0;
        _ic2eq = 0.0;
    }

    public double Process(in SvfCoefficients c, double x)
    {
        double a1 = 1.0 / (1.0 + c.G * (c.G + c.K));
        double a2 = c.G * a1;
        double a3 = c.G * a2;

        double v3 = x - _ic2eq;
        double v1 = a1 * _ic1eq + a2 * v3;
        double v2 = _ic2eq + a2 * _ic1eq + a3 * v3;
        _ic1eq = 2.0 * v1 - _ic1eq;
        _ic2eq = 2.0 * v2 - _ic2eq;

        return c.M0 * x + c.M1 * v1 + c.M2 * v2;
    }
}
```

- [ ] **Step 2: Write the conformance test**

The running code is measured with a steady-state sine probe placed exactly on an FFT bin, so the correlation is leakage-free. Settling length comes from the pole radius.

`tests/Kontur.Dsp.Tests/SectionConformanceTests.cs`:

```csharp
using System;
using Kontur.Dsp;
using Xunit;

namespace Kontur.Dsp.Tests;

/// <summary>Proves the per-sample state update realises the analytic response Task 3 validated.
/// Task 3 tests the formulas; this tests the code that runs them.</summary>
public class SectionConformanceTests
{
    const int Window = 65536;
    const double Fs = 48000.0;

    static double MeasureDb(FilterType type, double f0, double gainDb, double q, int bin)
    {
        var c = SvfCoefficients.For(type, f0, gainDb, q, Fs);

        c.ToBiquad(out _, out _, out _, out _, out double a2);
        double radius = Math.Sqrt(Math.Abs(a2));
        int settle = 1024;
        if (radius > 0.0 && radius < 1.0)
        {
            double n = 16.1 / -Math.Log(radius);
            settle = n > 4_000_000 ? 4_000_000 : (int)Math.Ceiling(n);
            if (settle < 1024) settle = 1024;
        }

        var s = new SvfSection();
        s.Reset();
        double tau = 2.0 * Math.PI * bin / Window;
        for (int n2 = 0; n2 < settle; n2++) s.Process(in c, Math.Sin(tau * n2));

        double re = 0.0, im = 0.0;
        for (int n2 = 0; n2 < Window; n2++)
        {
            double y = s.Process(in c, Math.Sin(tau * (settle + n2)));
            re += y * Math.Cos(tau * n2);
            im += y * Math.Sin(tau * n2);
        }
        return 20.0 * Math.Log10(2.0 * Math.Sqrt(re * re + im * im) / Window);
    }

    [Theory]
    [InlineData(FilterType.Bell,      1000.0, -12.0, 4.0,   1000.0)]
    [InlineData(FilterType.Bell,      1000.0,  12.0, 0.707, 1000.0)]
    [InlineData(FilterType.Bell,       100.0, -12.0, 16.0,   100.0)]  // the surgical case
    [InlineData(FilterType.LowShelf,   200.0,   6.0, 0.707,  200.0)]
    [InlineData(FilterType.HighShelf, 6000.0,  -6.0, 0.707, 6000.0)]
    [InlineData(FilterType.LowCut,     100.0,   0.0, 0.707,  100.0)]
    [InlineData(FilterType.HighCut,   8000.0,   0.0, 0.707, 8000.0)]
    [InlineData(FilterType.BandPass,  1000.0,   0.0, 4.0,   1000.0)]
    [InlineData(FilterType.AllPass,   1000.0,   0.0, 2.0,   1000.0)]
    [InlineData(FilterType.Bell,      5000.0,  -6.0, 2.0,   3000.0)]  // off-centre probe
    public void RunningSection_MatchesAnalyticResponse(
        FilterType type, double f0, double gainDb, double q, double probeHz)
    {
        int bin = (int)Math.Round(probeHz * Window / Fs);
        if (bin < 1) bin = 1;
        double exactProbe = bin * Fs / Window;

        var c = SvfCoefficients.For(type, f0, gainDb, q, Fs);
        double expected = c.MagnitudeDb(exactProbe, Fs);
        double measured = MeasureDb(type, f0, gainDb, q, bin);

        Assert.True(Math.Abs(measured - expected) < 0.02,
            $"{type} @{f0}Hz g={gainDb} Q={q}: measured {measured:F4} dB, " +
            $"analytic {expected:F4} dB at {exactProbe:F2} Hz");
    }

    [Fact]
    public void Reset_ClearsState()
    {
        var c = SvfCoefficients.For(FilterType.Bell, 1000.0, 12.0, 4.0, Fs);
        var s = new SvfSection();
        for (int i = 0; i < 100; i++) s.Process(in c, 1.0);
        s.Reset();
        Assert.Equal(0.0, s.Process(in c, 0.0), 12);
    }
}
```

- [ ] **Step 3: Run** — expected all pass. Takes a few seconds: the surgical case settles for tens of thousands of samples.

- [ ] **Step 4: Commit** — `git commit -m "feat(dsp): add TPT state-variable section with steady-state conformance"`

---

## Task 5: Butterworth cascade for cut slopes

**Files:** Create `src/Kontur.Dsp/Butterworth.cs`. Test: `tests/Kontur.Dsp.Tests/ButterworthTests.cs`.

**Interfaces:** Consumes `System` and `SvfCoefficients` (test only). Produces `Butterworth`.

- [ ] **Step 1: Write it**

`src/Kontur.Dsp/Butterworth.cs`:

```csharp
using System;

namespace Kontur.Dsp;

/// <summary>Cut-filter slopes as cascaded Butterworth sections. A 96 dB/oct cut is order 16,
/// which is eight second-order sections.</summary>
public static class Butterworth
{
    public const int MaxSections = 8;

    static readonly int[] ValidSlopes = { 6, 12, 18, 24, 36, 48, 72, 96 };

    public static bool IsValidSlope(int slopeDbPerOct)
    {
        for (int i = 0; i < ValidSlopes.Length; i++)
            if (ValidSlopes[i] == slopeDbPerOct) return true;
        return false;
    }

    public static int Order(int slopeDbPerOct) => slopeDbPerOct / 6;

    public static bool HasFirstOrderSection(int slopeDbPerOct) => Order(slopeDbPerOct) % 2 != 0;

    public static int BiquadSectionCount(int slopeDbPerOct) => Order(slopeDbPerOct) / 2;

    /// <summary>Fills the Q of each second-order section: Q_i = 1/(2 cos((2i+1)pi/(2n))).</summary>
    public static void FillQ(Span<double> destination, int slopeDbPerOct)
    {
        int n = Order(slopeDbPerOct);
        int count = n / 2;
        for (int i = 0; i < count; i++)
            destination[i] = 1.0 / (2.0 * Math.Cos((2.0 * i + 1.0) * Math.PI / (2.0 * n)));
    }
}
```

- [ ] **Step 2: Write the test**

`tests/Kontur.Dsp.Tests/ButterworthTests.cs`:

```csharp
using System;
using Kontur.Dsp;
using Xunit;

namespace Kontur.Dsp.Tests;

public class ButterworthTests
{
    [Theory]
    [InlineData(6, 1, true, 0)]
    [InlineData(12, 2, false, 1)]
    [InlineData(18, 3, true, 1)]
    [InlineData(24, 4, false, 2)]
    [InlineData(48, 8, false, 4)]
    [InlineData(96, 16, false, 8)]
    public void Order_AndSectionCounts(int slope, int order, bool firstOrder, int biquads)
    {
        Assert.Equal(order, Butterworth.Order(slope));
        Assert.Equal(firstOrder, Butterworth.HasFirstOrderSection(slope));
        Assert.Equal(biquads, Butterworth.BiquadSectionCount(slope));
    }

    [Fact]
    public void FillQ_MatchesKnownButterworthValues()
    {
        Span<double> q2 = stackalloc double[1];
        Butterworth.FillQ(q2, 12);
        Assert.Equal(0.70711, q2[0], 5);

        Span<double> q4 = stackalloc double[2];
        Butterworth.FillQ(q4, 24);
        Assert.Equal(0.54120, q4[0], 5);
        Assert.Equal(1.30656, q4[1], 5);

        Span<double> q8 = stackalloc double[4];
        Butterworth.FillQ(q8, 48);
        Assert.Equal(0.50979, q8[0], 5);
        Assert.Equal(0.60134, q8[1], 5);
        Assert.Equal(0.89998, q8[2], 5);
        Assert.Equal(2.56292, q8[3], 5);
    }

    [Fact]
    public void EveryValidSlope_FitsWithinMaxSections()
    {
        foreach (int slope in new[] { 6, 12, 18, 24, 36, 48, 72, 96 })
        {
            Assert.True(Butterworth.IsValidSlope(slope));
            Assert.True(Butterworth.BiquadSectionCount(slope) <= Butterworth.MaxSections);
        }
        Assert.False(Butterworth.IsValidSlope(30));
    }

    [Fact]
    public void CascadedCut_IsMinus3dBAtCorner()
    {
        // A Butterworth cascade is -3.0103 dB at its corner regardless of order.
        const double fs = 48000.0, f0 = 1000.0;
        foreach (int slope in new[] { 12, 24, 48 })
        {
            Span<double> qs = stackalloc double[Butterworth.MaxSections];
            Butterworth.FillQ(qs, slope);
            double db = 0.0;
            for (int i = 0; i < Butterworth.BiquadSectionCount(slope); i++)
                db += SvfCoefficients.For(FilterType.LowCut, f0, 0.0, qs[i], fs).MagnitudeDb(f0, fs);
            Assert.Equal(-3.0103, db, 3);
        }
    }
}
```

- [ ] **Step 3: Run and commit** — `git commit -m "feat(dsp): add Butterworth cascade for selectable cut slopes"`

---

## Task 6: EqBand

**Files:** Create `src/Kontur.Dsp/EqBand.cs`. Test: `tests/Kontur.Dsp.Tests/EqBandTests.cs`.

**Interfaces:** Consumes `BandParameters`, `SvfCoefficients`, `SvfSection`, `Butterworth`. Produces `EqBand` with `ProcessSample(double x, int channel)`.

- [ ] **Step 1: Write it**

`src/Kontur.Dsp/EqBand.cs`:

```csharp
using System;

namespace Kontur.Dsp;

/// <summary>One band: up to eight cascaded SVF sections, per channel, plus routing and
/// enablement. Two section arrays because a stereo band filters both channels and they must
/// not share integrator state — sharing it leaks one channel into the other.</summary>
public sealed class EqBand
{
    const int Channels = 2;

    readonly SvfCoefficients[] _coeffs = new SvfCoefficients[Butterworth.MaxSections];
    readonly SvfSection[] _left = new SvfSection[Butterworth.MaxSections];
    readonly SvfSection[] _right = new SvfSection[Butterworth.MaxSections];
    int _count;
    BandParameters _p = BandParameters.Default();
    double _sampleRate = 48000.0;

    public bool IsActive => _p.Enabled && !_p.Bypassed && _count > 0;
    public ChannelRouting Routing => _p.Routing;
    public BandParameters Parameters => _p;

    public void SetParameters(in BandParameters p, double sampleRate)
    {
        _p = p.Clamped(sampleRate);
        _sampleRate = sampleRate;
        Rebuild();
    }

    void Rebuild()
    {
        _count = 0;
        switch (_p.Type)
        {
            case FilterType.LowCut:
            case FilterType.HighCut:
            {
                int slope = Butterworth.IsValidSlope(_p.SlopeDbPerOct) ? _p.SlopeDbPerOct : 12;
                Span<double> qs = stackalloc double[Butterworth.MaxSections];
                Butterworth.FillQ(qs, slope);
                int n = Butterworth.BiquadSectionCount(slope);
                for (int i = 0; i < n; i++)
                    _coeffs[_count++] = SvfCoefficients.For(_p.Type, _p.FrequencyHz, 0.0, qs[i], _sampleRate);
                if (Butterworth.HasFirstOrderSection(slope))
                    _coeffs[_count++] = SvfCoefficients.For(_p.Type, _p.FrequencyHz, 0.0, 0.5, _sampleRate);
                break;
            }
            case FilterType.Tilt:
            {
                double half = _p.GainDb * 0.5;
                _coeffs[_count++] = SvfCoefficients.For(FilterType.LowShelf, _p.FrequencyHz, -half, _p.Q, _sampleRate);
                _coeffs[_count++] = SvfCoefficients.For(FilterType.HighShelf, _p.FrequencyHz, half, _p.Q, _sampleRate);
                break;
            }
            default:
                _coeffs[_count++] = SvfCoefficients.For(_p.Type, _p.FrequencyHz, _p.GainDb, _p.Q, _sampleRate);
                break;
        }
        Reset();
    }

    public void Reset()
    {
        for (int i = 0; i < Butterworth.MaxSections; i++)
        {
            _left[i].Reset();
            _right[i].Reset();
        }
    }

    public double ProcessSample(double x, int channel)
    {
        if (channel == 0)
            for (int i = 0; i < _count; i++) x = _left[i].Process(in _coeffs[i], x);
        else
            for (int i = 0; i < _count; i++) x = _right[i].Process(in _coeffs[i], x);
        return x;
    }

    public double MagnitudeDb(double freqHz)
    {
        if (!IsActive) return 0.0;
        double db = 0.0;
        for (int i = 0; i < _count; i++) db += _coeffs[i].MagnitudeDb(freqHz, _sampleRate);
        return db;
    }
}
```

- [ ] **Step 2: Write the test**

`tests/Kontur.Dsp.Tests/EqBandTests.cs`:

```csharp
using System;
using Kontur.Dsp;
using Xunit;

namespace Kontur.Dsp.Tests;

public class EqBandTests
{
    const double Fs = 48000.0;

    static EqBand Band(BandParameters p)
    {
        var b = new EqBand();
        b.SetParameters(in p, Fs);
        return b;
    }

    [Fact]
    public void Bell_ReportsItsGainAtCentre()
    {
        var b = Band(BandParameters.Default() with { GainDb = -6.0, Q = 2.0 });
        Assert.Equal(-6.0, b.MagnitudeDb(1000.0), 6);
    }

    [Fact]
    public void Tilt_FallsLowAndRisesHigh()
    {
        var b = Band(BandParameters.Default() with
        {
            Type = FilterType.Tilt, FrequencyHz = 1000.0, GainDb = 6.0, Q = 0.5,
        });
        Assert.True(b.MagnitudeDb(20.0) < -2.4, $"low end was {b.MagnitudeDb(20.0):F2} dB");
        Assert.True(b.MagnitudeDb(20000.0) > 2.4, $"high end was {b.MagnitudeDb(20000.0):F2} dB");
        Assert.Equal(0.0, b.MagnitudeDb(1000.0), 3);
    }

    [Fact]
    public void Cut_SlopeSteepensWithSetting()
    {
        double At(int slope)
        {
            var b = Band(BandParameters.Default() with
            {
                Type = FilterType.LowCut, FrequencyHz = 1000.0, SlopeDbPerOct = slope,
            });
            return b.MagnitudeDb(250.0);   // two octaves below
        }
        double s12 = At(12), s24 = At(24), s48 = At(48);
        Assert.True(s24 < s12 - 10, $"24 dB/oct ({s24:F1}) should cut far more than 12 ({s12:F1})");
        Assert.True(s48 < s24 - 10, $"48 dB/oct ({s48:F1}) should cut far more than 24 ({s24:F1})");
    }

    [Fact]
    public void Bypassed_AndDisabled_AreInactiveAndFlat()
    {
        var bypassed = Band(BandParameters.Default() with { GainDb = 12.0, Bypassed = true });
        var disabled = Band(BandParameters.Default() with { GainDb = 12.0, Enabled = false });
        Assert.False(bypassed.IsActive);
        Assert.False(disabled.IsActive);
        Assert.Equal(0.0, bypassed.MagnitudeDb(1000.0), 9);
        Assert.Equal(0.0, disabled.MagnitudeDb(1000.0), 9);
    }

    [Fact]
    public void ZeroGainBell_PassesSignalUnchanged()
    {
        var b = Band(BandParameters.Default());
        for (int i = 0; i < 1000; i++)
        {
            double x = Math.Sin(i * 0.05);
            Assert.Equal(x, b.ProcessSample(x, 0), 9);
        }
    }

    [Fact]
    public void Channels_DoNotShareState()
    {
        var b = Band(BandParameters.Default() with { GainDb = 12.0, Q = 4.0 });
        for (int i = 0; i < 500; i++) b.ProcessSample(Math.Sin(i * 0.13), 0);
        for (int i = 0; i < 500; i++)
            Assert.Equal(0.0, b.ProcessSample(0.0, 1), 12);
    }
}
```

- [ ] **Step 3: Run and commit** — `git commit -m "feat(dsp): add EqBand with cut cascades, tilt composition and per-channel state"`

---

## Task 7: EqEngine

**Files:** Create `src/Kontur.Dsp/EqEngine.cs`. Test: `tests/Kontur.Dsp.Tests/EqEngineTests.cs`.

**Interfaces:** Consumes `EqBand`, `BandParameters`, `ChannelRouting`. Produces `EqEngine`.

- [ ] **Step 1: Write it**

`src/Kontur.Dsp/EqEngine.cs`:

```csharp
using System;

namespace Kontur.Dsp;

/// <summary>The band list and the process path. Solo is global: if any band is soloed, only
/// soloed bands are audible.</summary>
public sealed class EqEngine
{
    public const int MaxBands = 20;

    readonly EqBand[] _bands = new EqBand[MaxBands];
    readonly BandParameters[] _params = new BandParameters[MaxBands];
    double _sampleRate = 48000.0;
    int _bandCount;
    double _preampGain = 1.0;

    public EqEngine()
    {
        for (int i = 0; i < MaxBands; i++)
        {
            _bands[i] = new EqBand();
            _params[i] = BandParameters.Default();
            _bands[i].SetParameters(in _params[i], _sampleRate);
        }
    }

    public double SampleRate
    {
        get => _sampleRate;
        set
        {
            _sampleRate = value;
            for (int i = 0; i < MaxBands; i++) _bands[i].SetParameters(in _params[i], _sampleRate);
        }
    }

    public int BandCount
    {
        get => _bandCount;
        set => _bandCount = value < 0 ? 0 : (value > MaxBands ? MaxBands : value);
    }

    public double PreampDb
    {
        get => 20.0 * Math.Log10(_preampGain);
        set => _preampGain = Math.Pow(10.0, value / 20.0);
    }

    public bool Bypassed { get; set; }

    public void SetBand(int index, in BandParameters p)
    {
        if (index < 0 || index >= MaxBands) return;
        _params[index] = p.Clamped(_sampleRate);
        _bands[index].SetParameters(in _params[index], _sampleRate);
    }

    public BandParameters GetBand(int index)
        => index < 0 || index >= MaxBands ? BandParameters.Default() : _params[index];

    public void Reset()
    {
        for (int i = 0; i < MaxBands; i++) _bands[i].Reset();
    }

    bool AnySoloed()
    {
        for (int i = 0; i < _bandCount; i++)
            if (_params[i].Soloed && _params[i].Enabled && !_params[i].Bypassed) return true;
        return false;
    }

    bool Audible(int i, bool soloing) => _bands[i].IsActive && (!soloing || _params[i].Soloed);

    public void ProcessBlock(Span<double> left, Span<double> right)
    {
        if (Bypassed) return;
        bool soloing = AnySoloed();
        int n = left.Length < right.Length ? left.Length : right.Length;

        for (int s = 0; s < n; s++)
        {
            double l = left[s] * _preampGain;
            double r = right[s] * _preampGain;

            for (int i = 0; i < _bandCount; i++)
            {
                if (!Audible(i, soloing)) continue;
                switch (_params[i].Routing)
                {
                    case ChannelRouting.Left:
                        l = _bands[i].ProcessSample(l, 0);
                        break;
                    case ChannelRouting.Right:
                        r = _bands[i].ProcessSample(r, 1);
                        break;
                    case ChannelRouting.Mid:
                    {
                        double m = (l + r) * 0.5, sd = (l - r) * 0.5;
                        m = _bands[i].ProcessSample(m, 0);
                        l = m + sd; r = m - sd;
                        break;
                    }
                    case ChannelRouting.Side:
                    {
                        double m = (l + r) * 0.5, sd = (l - r) * 0.5;
                        sd = _bands[i].ProcessSample(sd, 1);
                        l = m + sd; r = m - sd;
                        break;
                    }
                    default:
                        l = _bands[i].ProcessSample(l, 0);
                        r = _bands[i].ProcessSample(r, 1);
                        break;
                }
            }

            left[s] = l;
            right[s] = r;
        }
    }

    /// <summary>Composite response in dB, preamp included.</summary>
    public double MagnitudeDb(double freqHz)
    {
        if (Bypassed) return 0.0;
        bool soloing = AnySoloed();
        double db = PreampDb;
        for (int i = 0; i < _bandCount; i++)
            if (Audible(i, soloing)) db += _bands[i].MagnitudeDb(freqHz);
        return db;
    }

    /// <summary>The preamp that stops the current curve clipping: minus the composite peak,
    /// never above 0 dB. Omitting this is why so many pasted presets clip.</summary>
    public double AutoPreampDb()
    {
        double saved = PreampDb;
        PreampDb = 0.0;
        double peak = double.NegativeInfinity;
        for (int i = 0; i < 512; i++)
        {
            double db = MagnitudeDb(20.0 * Math.Pow(1000.0, i / 511.0));
            if (db > peak) peak = db;
        }
        PreampDb = saved;
        if (double.IsNegativeInfinity(peak) || peak <= 0.0) return 0.0;
        return -peak;
    }
}
```

- [ ] **Step 2: Write the test**

`tests/Kontur.Dsp.Tests/EqEngineTests.cs`:

```csharp
using System;
using Kontur.Dsp;
using Xunit;

namespace Kontur.Dsp.Tests;

public class EqEngineTests
{
    static EqEngine Engine(params BandParameters[] bands)
    {
        var e = new EqEngine { SampleRate = 48000.0, BandCount = bands.Length };
        for (int i = 0; i < bands.Length; i++) e.SetBand(i, in bands[i]);
        return e;
    }

    [Fact]
    public void CompositeResponse_IsTheSumOfBands()
    {
        var e = Engine(
            BandParameters.Default() with { FrequencyHz = 100.0, GainDb = 6.0, Q = 1.0 },
            BandParameters.Default() with { FrequencyHz = 5000.0, GainDb = -4.0, Q = 2.0 });

        var p0 = e.GetBand(0); var p1 = e.GetBand(1);
        var b0 = new EqBand(); b0.SetParameters(in p0, 48000.0);
        var b1 = new EqBand(); b1.SetParameters(in p1, 48000.0);

        foreach (double f in new[] { 50.0, 100.0, 1000.0, 5000.0, 15000.0 })
            Assert.Equal(b0.MagnitudeDb(f) + b1.MagnitudeDb(f), e.MagnitudeDb(f), 9);
    }

    [Fact]
    public void Bypass_IsBitIdentical()
    {
        var e = Engine(BandParameters.Default() with { GainDb = 12.0, Q = 3.0 });
        e.Bypassed = true;
        var l = new double[256]; var r = new double[256];
        var lc = new double[256]; var rc = new double[256];
        for (int i = 0; i < 256; i++) { l[i] = lc[i] = Math.Sin(i * 0.1); r[i] = rc[i] = Math.Cos(i * 0.1); }
        e.ProcessBlock(l, r);
        for (int i = 0; i < 256; i++) { Assert.Equal(lc[i], l[i]); Assert.Equal(rc[i], r[i]); }
    }

    [Fact]
    public void AllBandsFlat_LeavesSignalEssentiallyUntouched()
    {
        var e = Engine(BandParameters.Default(), BandParameters.Default() with { FrequencyHz = 400.0 });
        var l = new double[4096]; var r = new double[4096];
        var lc = new double[4096];
        for (int i = 0; i < l.Length; i++) { l[i] = lc[i] = Math.Sin(i * 0.03); r[i] = l[i]; }
        e.ProcessBlock(l, r);
        double worst = 0.0;
        for (int i = 0; i < l.Length; i++) worst = Math.Max(worst, Math.Abs(l[i] - lc[i]));
        Assert.True(worst < 1e-7, $"flat chain altered the signal by {worst:E3}");
    }

    [Fact]
    public void Solo_SilencesTheOtherBands()
    {
        var e = Engine(
            BandParameters.Default() with { FrequencyHz = 100.0, GainDb = 6.0 },
            BandParameters.Default() with { FrequencyHz = 5000.0, GainDb = -6.0, Soloed = true });
        Assert.Equal(-6.0, e.MagnitudeDb(5000.0), 6);
        Assert.True(Math.Abs(e.MagnitudeDb(100.0)) < 0.5, "the un-soloed band should not contribute");
    }

    [Fact]
    public void Stereo_SilentChannelStaysSilent()
    {
        var e = Engine(BandParameters.Default() with { GainDb = 12.0, Q = 4.0 });
        var l = new double[512]; var r = new double[512];
        for (int i = 0; i < 512; i++) { l[i] = Math.Sin(i * 0.13); r[i] = 0.0; }
        e.ProcessBlock(l, r);
        for (int i = 0; i < 512; i++) Assert.Equal(0.0, r[i], 12);
    }

    [Fact]
    public void AutoPreamp_CancelsTheCurvePeak()
    {
        var e = Engine(BandParameters.Default() with { GainDb = 9.0, Q = 1.0 });
        double preamp = e.AutoPreampDb();
        Assert.True(preamp < 0.0);
        e.PreampDb = preamp;
        for (int i = 0; i < 512; i++)
            Assert.True(e.MagnitudeDb(20.0 * Math.Pow(1000.0, i / 511.0)) <= 1e-6);
    }

    [Fact]
    public void AutoPreamp_IsZeroForACutOnlyCurve()
    {
        var e = Engine(BandParameters.Default() with { GainDb = -9.0, Q = 1.0 });
        Assert.Equal(0.0, e.AutoPreampDb(), 9);
    }
}
```

- [ ] **Step 3: Run and commit** — `git commit -m "feat(dsp): add EqEngine with routing, solo, composite response and auto-preamp"`

---

## Task 8: The zero-allocation guarantee

**Files:** Test `tests/Kontur.Dsp.Tests/AllocationTests.cs`. Modify whatever Task 7 left allocating.

**Interfaces:** Consumes `EqEngine`. Produces nothing new — this task changes code until the assertion holds.

- [ ] **Step 1: Write the assertion**

`tests/Kontur.Dsp.Tests/AllocationTests.cs`:

```csharp
using System;
using Kontur.Dsp;
using Xunit;

namespace Kontur.Dsp.Tests;

/// <summary>Zero allocation on the process path is a testable property, not an aspiration.
/// At a 3 ms buffer, one allocation per block is a GC pause in the audio thread.</summary>
public class AllocationTests
{
    [Fact]
    public void ProcessBlock_AllocatesNothing()
    {
        var e = new EqEngine { SampleRate = 48000.0, BandCount = 20 };
        for (int i = 0; i < 20; i++)
        {
            e.SetBand(i, BandParameters.Default() with
            {
                FrequencyHz = 30.0 * Math.Pow(1.35, i),
                GainDb = i % 2 == 0 ? 3.0 : -3.0,
                Q = 1.0 + i * 0.2,
                Routing = (ChannelRouting)(i % 5),
                Type = (FilterType)(i % 9),
                SlopeDbPerOct = 24,
            });
        }

        var l = new double[512];
        var r = new double[512];
        for (int i = 0; i < 512; i++) { l[i] = Math.Sin(i * 0.07); r[i] = Math.Cos(i * 0.07); }

        e.ProcessBlock(l, r);   // warm up: JIT and any first-call setup
        e.ProcessBlock(l, r);

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int k = 0; k < 100; k++) e.ProcessBlock(l, r);
        long after = GC.GetAllocatedBytesForCurrentThread();

        Assert.Equal(0, after - before);
    }

    [Fact]
    public void MagnitudeDb_AllocatesNothing()
    {
        var e = new EqEngine { SampleRate = 48000.0, BandCount = 8 };
        for (int i = 0; i < 8; i++)
            e.SetBand(i, BandParameters.Default() with { FrequencyHz = 100.0 * (i + 1), GainDb = 2.0 });

        e.MagnitudeDb(1000.0);

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 512; i++) e.MagnitudeDb(20.0 * Math.Pow(1000.0, i / 511.0));
        long after = GC.GetAllocatedBytesForCurrentThread();

        Assert.Equal(0, after - before);
    }
}
```

- [ ] **Step 2: Run and fix what it finds**

Run: `& "$env:USERPROFILE\Claude\tools\dotnet\dotnet.exe" test --nologo --filter "FullyQualifiedName~AllocationTests"`

Likely culprits if it fails: a lambda capturing state, a `params` array, an iterator, or boxing an enum in a switch. **Fix the code, never the assertion.**

- [ ] **Step 3: Commit** — `git commit -m "test(dsp): assert zero allocation on the process and response paths"`

---

## Task 9: Offline WAV proof

End-to-end evidence that the engine does to real audio what the analytic response says it will.

**Files:** Create `tools/Kontur.Offline/Kontur.Offline.csproj`, `tools/Kontur.Offline/WavIo.cs`, `tools/Kontur.Offline/Program.cs`. Test: `tests/Kontur.Dsp.Tests/EndToEndTests.cs`.

**Interfaces:** Consumes `EqEngine`. Produces `Kontur.Offline` CLI and `WavIo.Read`/`WavIo.Write`.

- [ ] **Step 1: Create the project**

```powershell
$dn = "$env:USERPROFILE\Claude\tools\dotnet\dotnet.exe"
& $dn new console -n Kontur.Offline -o tools/Kontur.Offline --framework net9.0
& $dn sln add tools/Kontur.Offline/Kontur.Offline.csproj
& $dn add tools/Kontur.Offline/Kontur.Offline.csproj reference src/Kontur.Dsp/Kontur.Dsp.csproj
```

- [ ] **Step 2: Write the WAV reader and writer**

`tools/Kontur.Offline/WavIo.cs` — minimal RIFF, 16-bit PCM and 32-bit float, mono or stereo:

```csharp
using System;
using System.IO;

namespace Kontur.Offline;

public sealed class AudioBuffer
{
    public double[] Left = Array.Empty<double>();
    public double[] Right = Array.Empty<double>();
    public int SampleRate;
    public bool IsStereo;
}

public static class WavIo
{
    public static AudioBuffer Read(string path)
    {
        using var fs = File.OpenRead(path);
        using var br = new BinaryReader(fs);

        if (new string(br.ReadChars(4)) != "RIFF") throw new InvalidDataException("not a RIFF file");
        br.ReadInt32();
        if (new string(br.ReadChars(4)) != "WAVE") throw new InvalidDataException("not a WAVE file");

        int channels = 0, sampleRate = 0, bits = 0, format = 0;
        byte[] data = Array.Empty<byte>();

        while (fs.Position + 8 <= fs.Length)
        {
            string id = new string(br.ReadChars(4));
            int size = br.ReadInt32();
            long next = fs.Position + size + (size & 1);
            if (id == "fmt ")
            {
                format = br.ReadInt16();
                channels = br.ReadInt16();
                sampleRate = br.ReadInt32();
                br.ReadInt32();
                br.ReadInt16();
                bits = br.ReadInt16();
            }
            else if (id == "data")
            {
                data = br.ReadBytes(size);
            }
            if (next > fs.Length) break;
            fs.Position = next;
        }

        if (channels is < 1 or > 2) throw new InvalidDataException($"unsupported channel count {channels}");
        bool isFloat = format == 3;
        if (!isFloat && format != 1) throw new InvalidDataException($"unsupported format tag {format}");
        if (!isFloat && bits != 16) throw new InvalidDataException($"unsupported PCM depth {bits}");
        if (isFloat && bits != 32) throw new InvalidDataException($"unsupported float depth {bits}");

        int bytesPerSample = bits / 8;
        int frames = data.Length / (bytesPerSample * channels);
        var buf = new AudioBuffer
        {
            SampleRate = sampleRate,
            IsStereo = channels == 2,
            Left = new double[frames],
            Right = new double[frames],
        };

        for (int i = 0; i < frames; i++)
        {
            for (int ch = 0; ch < channels; ch++)
            {
                int off = (i * channels + ch) * bytesPerSample;
                double v = isFloat
                    ? BitConverter.ToSingle(data, off)
                    : BitConverter.ToInt16(data, off) / 32768.0;
                if (ch == 0) buf.Left[i] = v; else buf.Right[i] = v;
            }
            if (channels == 1) buf.Right[i] = buf.Left[i];
        }
        return buf;
    }

    /// <summary>Writes 32-bit float so the round trip adds no quantisation of its own.</summary>
    public static void Write(string path, AudioBuffer buf)
    {
        int channels = buf.IsStereo ? 2 : 1;
        int frames = buf.Left.Length;
        int dataBytes = frames * channels * 4;

        using var fs = File.Create(path);
        using var bw = new BinaryWriter(fs);
        bw.Write("RIFF".ToCharArray());
        bw.Write(36 + dataBytes);
        bw.Write("WAVE".ToCharArray());
        bw.Write("fmt ".ToCharArray());
        bw.Write(16);
        bw.Write((short)3);                 // IEEE float
        bw.Write((short)channels);
        bw.Write(buf.SampleRate);
        bw.Write(buf.SampleRate * channels * 4);
        bw.Write((short)(channels * 4));
        bw.Write((short)32);
        bw.Write("data".ToCharArray());
        bw.Write(dataBytes);

        for (int i = 0; i < frames; i++)
        {
            bw.Write((float)buf.Left[i]);
            if (channels == 2) bw.Write((float)buf.Right[i]);
        }
    }
}
```

- [ ] **Step 3: Write the CLI**

`tools/Kontur.Offline/Program.cs`:

```csharp
using System;
using System.Globalization;
using Kontur.Dsp;

namespace Kontur.Offline;

public static class Program
{
    public static int Main(string[] args)
    {
        if (args.Length < 2)
        {
            Console.Error.WriteLine(
                "usage: Kontur.Offline <in.wav> <out.wav> [type:freq:gain:q ...]\n" +
                "  example: Kontur.Offline in.wav out.wav Bell:1000:-6:2 HighShelf:8000:3:0.707");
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
```

- [ ] **Step 4: Write the end-to-end test**

This is the proof: process audio, measure what came out, compare to the advertised curve.

`tests/Kontur.Dsp.Tests/EndToEndTests.cs`:

```csharp
using System;
using Kontur.Dsp;
using Xunit;

namespace Kontur.Dsp.Tests;

public class EndToEndTests
{
    const double Fs = 48000.0;

    /// <summary>Feed a sine through the whole engine and confirm the level change matches the
    /// composite response. This is the claim the product makes, measured end to end.</summary>
    [Theory]
    [InlineData(100.0)]
    [InlineData(1000.0)]
    [InlineData(4000.0)]
    [InlineData(9000.0)]
    public void ProcessedAudio_MatchesTheAdvertisedCurve(double probeHz)
    {
        var e = new EqEngine { SampleRate = Fs, BandCount = 4 };
        e.SetBand(0, BandParameters.Default() with { Type = FilterType.LowShelf, FrequencyHz = 120.0, GainDb = 4.0, Q = 0.707 });
        e.SetBand(1, BandParameters.Default() with { FrequencyHz = 1000.0, GainDb = -5.0, Q = 2.0 });
        e.SetBand(2, BandParameters.Default() with { FrequencyHz = 4000.0, GainDb = 3.0, Q = 3.0 });
        e.SetBand(3, BandParameters.Default() with { Type = FilterType.HighShelf, FrequencyHz = 9000.0, GainDb = -3.0, Q = 0.707 });

        const int window = 65536;
        int bin = (int)Math.Round(probeHz * window / Fs);
        double exact = bin * Fs / window;
        double tau = 2.0 * Math.PI * bin / window;

        const int settle = 200_000;
        var l = new double[settle];
        var r = new double[settle];
        for (int i = 0; i < settle; i++) { l[i] = Math.Sin(tau * i); r[i] = l[i]; }
        e.ProcessBlock(l, r);

        var l2 = new double[window];
        var r2 = new double[window];
        for (int i = 0; i < window; i++) { l2[i] = Math.Sin(tau * (settle + i)); r2[i] = l2[i]; }
        e.ProcessBlock(l2, r2);

        double re = 0.0, im = 0.0;
        for (int i = 0; i < window; i++)
        {
            re += l2[i] * Math.Cos(tau * i);
            im += l2[i] * Math.Sin(tau * i);
        }
        double measuredDb = 20.0 * Math.Log10(2.0 * Math.Sqrt(re * re + im * im) / window);
        double expectedDb = e.MagnitudeDb(exact);

        Assert.True(Math.Abs(measuredDb - expectedDb) < 0.05,
            $"at {exact:F2} Hz: audio measured {measuredDb:F3} dB, curve advertised {expectedDb:F3} dB");
    }
}
```

- [ ] **Step 5: Run everything and commit**

```powershell
& "$env:USERPROFILE\Claude\tools\dotnet\dotnet.exe" build --nologo
& "$env:USERPROFILE\Claude\tools\dotnet\dotnet.exe" test --nologo
```

Expected: the full suite green.

```bash
git add -A
git commit -m "feat(offline): add WAV proof tool and end-to-end response verification"
```

---

## Out of Phase 1, deliberately

Named so their absence is a decision rather than an oversight:

- **Parameter smoothing** (spec 4.6) — offline processing uses static parameters; smoothing is only exercised when a user drags a control, which is Phase 2.
- **Linear and natural phase** (spec 4.4) — Phase 4.
- **Dynamic EQ, per-band drive, oversampling** (spec 4.2, 4.5) — Phase 4.
- **Analyser** (spec 4.7) — Phase 2.
- **Measurement import, target curves, solver** (spec 5, 6) — Phase 3.
