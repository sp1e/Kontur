# Kontur — Design Specification

**Date:** 2026-08-29
**Status:** Approved (design). Implementation plan pending.
**Author:** Simon Pettersson, with Claude

---

## 1. What Kontur is

A desktop equaliser for Windows, built around one idea: **an EQ should never lie about
what it is doing.** It shows you the curve you asked for, the curve it actually
achieved, and the difference between them.

Two audiences, one engine:

- **Listening** — correct a headphone against a measured target. Initial target
  hardware is the Sennheiser Momentum 5 Wireless.
- **Production** — a parametric EQ good enough to mix and master through, later
  exposed as a CLAP/VST3 plugin.

### 1.1 Why this exists

The Momentum 5's onboard EQ is an 8-band graphic with a plus/minus 6 dB range and no
control over frequency or Q. Its treble smoothing and bass lift therefore cannot be
corrected on-device at all. The headphone does support **USB-C audio at 24-bit/96 kHz**,
enumerating as a standard USB DAC, so a PC-side EQ can process at full resolution with
no Bluetooth latency in the path. Moving correction to the host is not a convenience
here; it is the only place the correction can exist.

### 1.2 Non-goals

Explicitly out of scope, and to stay out of scope:

- Match EQ as a separate feature (the Section 6 solver subsumes it)
- Cloud licensing, paid tiers, activation servers
- Spatial audio, virtualisation, crossfeed
- Any "AI mastering assistant" or automatic-taste feature
- Mobile, web, or macOS builds

### 1.3 Licence position

Kontur is **not** a fork of, and contains no code from, `GareBear99/FreeEQ8` or its
fork `simonpsson/FreeEQ8`. Those are GPL-3.0. Kontur's filter mathematics derive from
the public **Audio EQ Cookbook** (Robert Bristow-Johnson) and Andrew Simper's published
TPT state-variable filter derivations, leaving Kontur free to choose its own licence.

---

## 2. Constraints that shaped this design

These are measured facts about the development machine as of 2026-08-29, not
assumptions:

| Constraint | Consequence |
|---|---|
| No administrator rights | No APO install, no virtual audio driver, no signed kernel component. System-wide capture must use a userland loopback bridge. |
| No MSVC, no CMake, no Rust, no MinGW | No C++ build, and **no .NET NativeAOT** (its Windows path requires the MSVC linker). |
| .NET 9 SDK 9.0.315 present (portable, `Claude\tools\dotnet`) | Primary implementation language is C#. |
| WebView2 Runtime 151.0.4129.107 present | UI can be HTML/TypeScript hosted in-process. |
| Node 24.16.0, Python 3.13.14, git 2.55 present | UI toolchain and analysis scripts are available. |
| nuget.org reachable (HTTP 200) | NuGet restore works. |

`DOTNET_ROOT` must **never** be set persistently to the portable SDK — doing so
previously broke every system .NET application on this machine. Build scripts invoke
`Claude\tools\dotnet\dotnet.exe` by absolute path instead.

### 2.1 The app/plugin tension, and its resolution

The approved scope is "both app and plugin from one shared DSP core", on a .NET stack.
These do not compose directly: plugin hosts load native DLLs with a C ABI and run a
hard real-time thread, and a garbage collector is hostile to that. NativeAOT would
bridge the gap but is unavailable (Section 2).

**Resolution — the core is shared as a proof, not as a binary:**

1. `Kontur.Dsp` is written in a deliberately portable subset of C#: structs, `Span<T>`,
   `double` arithmetic, no allocation, no LINQ, no async, no framework dependencies. It
   is C with C# syntax, because one day it may have to be C.
2. Its behaviour is pinned by a **golden-vector conformance suite** (Section 8).
3. When a native toolchain becomes available, the plugin is either a NativeAOT compile
   of that same core or a hand port to C++. **Either must pass the identical vectors,
   within the stated tolerance.**

The accepted cost: the plugin (Phase 5) is gated on a toolchain that does not yet
exist on this machine. Everything else ships without it.

---

## 3. Architecture

```
Kontur.Dsp        Pure DSP. No I/O, no threads, no dependencies. Headlessly testable.
Kontur.Profiles   Measurement import, target curves, the N-band fitting solver.
Kontur.Audio      NAudio/WASAPI. Devices, exclusive render, loopback bridge,
                  lock-free ring buffers, the real-time callback.
Kontur.Bridge     WebView2 IPC. Parameters down, spectrum and meter frames up.
Kontur.App        Thin WPF shell hosting WebView2. Contains no logic.
ui/               TypeScript + Canvas. Curve editor, graphic view, analyser.
Kontur.Tests      Golden vectors, property tests, allocation assertions.
```

`Kontur.Dsp` and `Kontur.Profiles` reference nothing else in the solution. That
isolation is what makes the Phase 5 port possible and the test suite fast.

### 3.1 Threading model

- **Real-time audio thread** reads an immutable parameter snapshot through a single
  atomic pointer swap. It never allocates, never locks, never blocks.
- **UI thread** mutates a parameter model, builds a fresh immutable snapshot off-thread,
  and publishes it with one atomic store. Old snapshots are collected normally, off the
  audio thread.
- **Analyser** — the audio thread writes into a lock-free single-producer/single-consumer
  ring buffer. A background thread performs FFT work and publishes display frames.
- `GCSettings.LatencyMode` is set to `SustainedLowLatency` while a stream is open.

### 3.2 IPC

Parameter changes travel as JSON over `CoreWebView2.PostWebMessageAsJson`. Spectrum and
meter frames are **not** sent as JSON — at 1024 bins and 60 Hz that is wasteful. They
use `CoreWebView2Environment.CreateSharedBuffer` plus `PostSharedBufferToScript`, giving
the UI a zero-copy `Float32Array` view over native memory.

### 3.3 State format

Presets and session state are JSON with an explicit `schemaVersion` integer. A preset
contains the band list, global settings, and a *reference* to a measurement profile
(by content hash and display name) rather than an embedded copy — so a preset never
silently carries stale measurement data.

---

## 4. The DSP core

### 4.1 Topology: TPT state-variable filter

Kontur uses **Simper's topology-preserving-transform SVF (trapezoidal integration)** as
the primary filter structure, not RBJ transposed-direct-form-II biquads.

Rationale: RBJ biquads are correct at rest, but their coefficients misbehave under
continuous modulation — which is precisely what dragging a node in the UI does. The TPT
SVF remains stable and click-free while coefficients change, and is better conditioned
at low frequencies. This is the single most consequential choice in the project.

Coefficients, per band, computed per block:

```
g  = tan(pi * f0 / fs)          // frequency warp
k  = 1 / Q                      // damping (bell uses k = 1 / (Q * A))
a1 = 1 / (1 + g * (g + k))
a2 = g * a1
a3 = g * a2
```

Per-sample update:

```
v3 = v0 - ic2eq
v1 = a1 * ic1eq + a2 * v3
v2 = ic2eq + a2 * ic1eq + a3 * v3
ic1eq = 2 * v1 - ic1eq
ic2eq = 2 * v2 - ic2eq
out = m0 * v0 + m1 * v1 + m2 * v2
```

Output mixing coefficients per filter type, with `A = 10^(gainDb / 40)`:

| Type | g | k | m0 | m1 | m2 |
|---|---|---|---|---|---|
| Lowpass | tan(pi f0/fs) | 1/Q | 0 | 0 | 1 |
| Highpass | tan(pi f0/fs) | 1/Q | 1 | -k | -1 |
| Bandpass | tan(pi f0/fs) | 1/Q | 0 | k | 0 |
| Notch | tan(pi f0/fs) | 1/Q | 1 | -k | 0 |
| Allpass | tan(pi f0/fs) | 1/Q | 1 | -2k | 0 |
| Bell | tan(pi f0/fs) | 1/(Q A) | 1 | k (A^2 - 1) | 0 |
| Low shelf | tan(pi f0/fs)/sqrt(A) | 1/Q | 1 | k (A - 1) | A^2 - 1 |
| High shelf | tan(pi f0/fs) sqrt(A) | 1/Q | A^2 | k (1 - A) A | 1 - A^2 |

**These coefficient forms are the intended implementation, not an assertion of
correctness.** They are validated in Phase 1 against analytically evaluated RBJ
cookbook transfer functions (Section 8.1). If a form is wrong, the golden vectors fail
and the form is corrected — that is the entire point of building the vectors first.

**Bandpass normalisation.** The SVF's raw `v1` output (`m1 = 1`) is the constant-skirt-gain
bandpass, whose peak gain at `f0` is exactly `Q` — measured as 20*log10(Q) to within 1e-4 dB at
Q = 0.707, 1.4, 4, 16 and 40. A user raising Q from 1 to 40 would get a 32 dB level jump from a
filter that should be unity-gain. `m1 = k` normalises the peak to unity and matches the RBJ
constant-0-dB-peak bandpass exactly. The table above carries the normalised form; do not
"simplify" it back to 1.

Two of the user-facing band types in Section 4.2 are not primitives in the table above:

- **Low cut** is a highpass; **high cut** is a lowpass. The UI names them by musical
  function, the engine implements them as the table's `Highpass` and `Lowpass` rows
  cascaded per Section 4.3. The naming difference is deliberate and lives only in the UI
  layer.
- **Tilt** is composed, not primitive: a low shelf at `f0` with gain `-g/2` and a high
  shelf at the same `f0` with gain `+g/2`, sharing one Q. It occupies one band slot and
  presents one node in the UI, but instantiates two SVF sections. It is validated in the
  golden vectors as a composed response, not as a table row.

### 4.2 Bands

Between **1 and 20** bands. Each band carries:

- **Type** — bell, low shelf, high shelf, low cut, high cut, notch, bandpass, tilt, allpass
- **Frequency** 10 Hz to 24 kHz (clamped below Nyquist at the active sample rate)
- **Gain** -30 to +30 dB (not applicable to cut/pass types)
- **Q** 0.025 to 40
- **Slope**, for cut types only: 6, 12, 18, 24, 36, 48, 72, 96 dB/oct
- **Channel routing** — Stereo, Left, Right, Mid, Side
- **Enabled**, **Bypass**, **Solo**
- **Proportional Q** flag — when set, Q widens as gain falls, mimicking analog behaviour
- **Dynamic mode** — off, or threshold / ratio / attack / release / direction (up or down)

**Solo** auditions that band's isolated output, not the composite. It is the single
most useful feature in a modern EQ and is routinely omitted from clones.

### 4.3 Cut filters

Cut filters of slope *s* dB/oct are implemented as a cascade of order `n = s / 6`
Butterworth sections: `floor(n/2)` second-order SVF sections with

```
Q_k = 1 / (2 * cos((2k + 1) * pi / (2n)))     for k = 0 .. floor(n/2) - 1
```

plus one first-order section when `n` is odd. A single band may therefore instantiate
up to eight SVF sections at 96 dB/oct.

### 4.4 Phase modes

**Zero latency** (default) — minimum-phase SVF cascade, no added delay.

**Natural phase** — analog-matched response shape; the same cascade with per-type
coefficient adjustment so the magnitude matches a prototype analog EQ rather than the
bilinear-transformed digital ideal.

**Linear phase** — and this is where Kontur deliberately differs from every EQ that
ships a fixed FIR length.

A linear-phase FIR of *N* taps at sample rate *fs* resolves frequency to `fs / N`. A
bell at `f0` with quality `Q` has bandwidth `f0 / Q`. When the bandwidth is narrower
than one bin, the filter physically cannot be realised — the response falls between
bins and the delivered gain is not the requested gain.

This is not hypothetical. The reference project this design was compared against uses a
fixed 4096-tap FIR and publishes the resulting failure: a -12 dB bell at 100 Hz with
Q = 16 delivers **-3.27 dB** at 44.1 kHz (bin spacing 10.8 Hz, bandwidth 6.25 Hz), and
at 192 kHz (bin spacing 46.9 Hz) the error reaches **+10.82 dB** — the filter boosts
where a cut was requested.

Kontur instead derives FIR length from the narrowest active band:

```
N >= k * fs / min over active bands of (f0 / Q),  rounded up to a power of two
```

with `k = 4` for adequate shape fidelity. The honest consequence is that a Q = 16 bell
at 100 Hz costs roughly 32768 taps and about 370 ms of latency at 44.1 kHz. Kontur
therefore:

1. **Displays** the latency the current curve demands, live, before you commit to it.
2. Lets you **cap** latency to a budget.
3. When the cap binds, **draws the achieved curve against the requested curve**, and
   names the specific bands that cannot be delivered.
4. Offers **hybrid mode**: broad bands run linear-phase, bands too narrow for the
   budget fall back to minimum phase. This is what good commercial EQs actually do.

A filter that silently misreports its own response is the single defect this project
most exists to avoid.

### 4.5 Saturation and oversampling

Optional per-band drive using a `tanh` waveshaper. Because waveshaping generates
harmonics above Nyquist, drive engages **polyphase half-band IIR oversampling** at
1x to 16x, and only when at least one band's drive is non-zero. In linear-phase mode the
oversampling filters are FIR to preserve phase linearity.

Changing the oversampling factor mid-stream crossfades over 64 samples rather than
switching hard, because IIR filter states differ between factors and a hard switch
clicks.

### 4.6 Parameter smoothing

Every continuous parameter is smoothed with a one-pole filter at a 20 ms time constant.
Coefficients recompute per block (default 64 samples), not per sample. Bypass and solo
switch over a 5 ms equal-power crossfade rather than instantly.

### 4.7 Analyser

**Multi-resolution FFT**, not a single window. One 4096-point FFT gives 10.8 Hz
resolution at 44.1 kHz — useless below 100 Hz, and needlessly fine above 5 kHz where
time resolution matters more. Kontur runs three concurrent windows (long for LF, medium,
short for HF) and splices them at fixed crossover frequencies, approximating constant-Q
behaviour across the display.

Modes: **pre**, **post**, **delta** (post minus pre), any combination overlaid.
Configurable ballistics — peak, RMS, slope compensation (0, 3, 4.5, 6 dB/oct).

---

## 5. Measurement import

Kontur never invents a correction curve. All correction originates in an imported
measurement.

**Supported formats**, auto-detected by content sniffing:

| Format | Shape |
|---|---|
| AutoEq CSV | `frequency,raw,smoothed,error,error_smoothed,equalization,parametric_eq,fixed_band_eq,equalized_raw,equalized_smoothed` |
| REW export | Tab or space delimited, `#`-prefixed comment header |
| squig.link | JSON array of `[frequency, dB]` pairs |
| Generic | Two-column CSV/TSV, frequency then dB |

Every imported profile records and displays its **provenance**: source filename, import
date, detected format, point count, frequency span, and a content hash. Provenance is
shown next to the curve at all times. A curve with unknown provenance is labelled as
such rather than presented as data.

**Target curves** shipped: Harman over-ear 2018, Harman in-ear 2019, flat, and
flat-with-tilt (adjustable dB/oct). Custom targets import through the same reader.

### 5.1 The Momentum 5 specifically

No verified frequency-response measurement for the Sennheiser Momentum 5 Wireless was
found in the AutoEq database or via public squig-style databases during design research.
Published reviews consistently describe the voicing as warm and dark, bass-forward, with
smoothed treble, and warmer than the Momentum 4 — but **a review consensus is not a
measurement, and Kontur will not ship one dressed as data.**

Until a measurement exists, the app is honest and empty for this headphone rather than
confidently wrong. When one appears — from AutoEq, a squig database, or a personal
measurement rig — it imports through the Section 5 path with no code change.

---

## 6. The fitting solver

Given a measurement `M(f)`, a target `T(f)`, and a band budget `N`, the solver finds
band parameters whose combined response best matches what is required.

The required EQ response is `R_desired(f) = T(f) - M(f)`.

**Algorithm:**

1. Resample `M` and `T` onto a shared log-spaced grid (512 points, 20 Hz to 20 kHz).
2. Smooth `M` — 1/12 octave by default, configurable.
3. Apply a **correction-bandwidth taper**: full correction from 20 Hz to 8 kHz, tapering
   to zero by 16 kHz. Coupler resonances make headphone measurements above roughly
   10 kHz unreliable, and correcting to unreliable data makes the result worse.
4. **Seed** — peak-pick the `N` largest extrema of `R_desired`. For each, set `f0` to the
   extremum frequency, `gain` to its value, and estimate `Q` from the local -3 dB width.
5. **Refine** — Levenberg-Marquardt over the `3N` free parameters, minimising
   log-frequency-weighted squared error, under box constraints: gain plus/minus 12 dB
   (default), Q in [0.3, 10], f in [20, 20000].
6. Optionally **reserve** band 1 as a low shelf and band N as a high shelf. Broad
   spectral tilts are what shelves are for, and reserving them markedly improves the fit
   at low N. Default on.
7. **Report** residual RMS error, worst-case deviation, and the frequency at which the
   worst case occurs. **Plot the residual curve.** When 8 bands cannot fix something,
   the user sees the thing that remains, not a green tick.
8. **Auto-preamp** — set preamp to `-max(R(f))` over the grid, clamped to at most 0 dB.
   Omitting this is why a large fraction of pasted AutoEq presets clip.

The solver is deterministic: the same inputs always produce the same output, which makes
it testable (Section 8.3).

---

## 7. The two views

Both views operate on the same engine. Band count means the same thing in both.

### 7.1 Visual (parametric)

Log-frequency axis, 20 Hz to 20 kHz. Vertical axis zoomable from plus/minus 3 to
plus/minus 30 dB.

- Draggable nodes; vertical drag is gain, horizontal is frequency
- Scroll wheel over a node adjusts Q; `Alt`+scroll adjusts it finely
- Right-click a node for the type menu; double-click empty space adds a band
- Composite curve drawn prominently, per-band ghost curves behind it
- Analyser behind both
- Measurement and target overlaid in visually distinct line styles
- In linear-phase mode with a binding latency cap, the **achieved** curve is drawn
  against the **requested** one (Section 4.4)

### 7.2 Graphic

The same engine projected onto fixed ISO centre frequencies. Selectable resolutions:
10, 15, 20, or 31 bands. Gain-only vertical faders, Q locked to band spacing.

Critically, the graphic view is a **second band set, not a destructive reprojection of
the first.** Initialising it from the parametric curve runs the Section 6 solver and
reports the fit error *before* you commit. Switching tabs never silently destroys a
curve. This is the one place where a naive implementation would quietly lose the user's
work, so it is specified explicitly.

### 7.3 Visual design

The UI follows Simon's established HTML artefact design language — dark ground, restrained
palette, colour used to carry meaning rather than decoration. Curve, analyser, target, and
residual must each be distinguishable by more than hue alone, since they overlay.

---

## 8. Testing strategy

### 8.1 Golden vectors

For every filter type, across a grid of (`f0`, `gain`, `Q`, `fs`), compute the realised
magnitude response and compare against the analytically evaluated RBJ cookbook transfer
function `|H(e^(j*omega))|`.

- Grid: f0 in {20, 50, 100, 500, 1k, 5k, 10k, 18k} Hz; gain in {-24, -12, -6, 0, +6,
  +12, +24} dB; Q in {0.3, 0.707, 1.4, 4, 16, 40}; fs in {44100, 48000, 96000, 192000}
- Tolerance: plus/minus 0.01 dB from 20 Hz to 0.45*fs; plus/minus 0.05 dB above that

**Nulls are excluded from the dB comparison.** Notch at `f0`, bandpass at DC and Nyquist, and
highpass at DC are infinitely deep; a dB difference there is a floating-point artefact, not a
disagreement. Any probe point where either response falls below **-80 dB (linear 1e-4)** is
skipped. Without this rule the suite reports 434 dB "errors" at a notch centre and no filter
ever passes.

**Measured headroom.** The full grid was swept during design, before any C# existed: 4 992
filter configurations, roughly 990 000 probe points, nulls excluded and bandpass normalised.
Worst-case agreement was **1.34e-07 dB**, giving the 0.01 dB tolerance about **75 000x** of
headroom. No cell requires a relaxed tolerance, so the escape hatch below should never fire —
if it does, something is wrong with the implementation rather than with the tolerance.

Should an extreme cell nonetheless miss the tolerance, **it must be named explicitly in the test
file alongside its measured deviation and the reason.** A tolerance is never widened globally to
make a suite go green; that is how a project ends up publishing a filter that delivers -3.27 dB
of a -12 dB request.

**This is the test that would have caught the -3.27 dB defect described in Section 4.4.**
It is written in Phase 1, before the audio path exists.

### 8.2 Property tests

- Bypass produces bit-identical output
- All bands at 0 dB produce output within -140 dBFS of the input
- Allpass conserves energy across the spectrum
- Any parameter change is click-free: no sample-to-sample discontinuity exceeding a
  threshold derived from the smoothing time constant
- The process callback allocates zero bytes — asserted via
  `GC.GetAllocatedBytesForCurrentThread()` sampled either side of the call

### 8.3 Solver tests

- Fitting a synthetic curve built from *n* known bands recovers it within tolerance when
  `N >= n`
- Residual error decreases monotonically as `N` increases from 1 to 20
- Auto-preamp always prevents the composite response from exceeding 0 dBFS
- Every supported import format round-trips to the same internal representation

### 8.4 Linear-phase tests

For each (f0, Q) in the grid, assert that the FIR length chosen satisfies the Section 4.4
inequality, and that the achieved magnitude matches the requested magnitude within
tolerance — or, when the latency cap binds, that the band is correctly reported as
underdelivered rather than silently applied.

---

## 9. Audio I/O

**Primary path** — WASAPI **exclusive mode** render to the Momentum 5 over USB-C at up to
24-bit/96 kHz. The headphone enumerates as a standard USB DAC, so this is a bit-exact
path with no Bluetooth codec or latency in it.

**Shared mode** is offered as a fallback for devices that refuse exclusive access.

**System-wide capture without a driver** — a loopback bridge: WASAPI loopback capture on
the default render endpoint, process, then render to the Momentum 5 as a separate
endpoint. Cost is roughly 20 to 50 ms of latency. Acceptable for listening, not for
tracking. This requires the system default output to be a device other than the
headphones, which the UI explains rather than assumes.

**Offline** — WAV in, WAV out, no hardware involved. This is what makes Phase 1 provable.

If administrator rights ever become available, an APO or virtual audio device slots in
behind the same `IAudioSource`/`IAudioSink` interface with no change to the engine.

---

## 10. Build order

| Phase | Contents | Provable by |
|---|---|---|
| **1** | `Kontur.Dsp` core, all filter types, minimum phase. Golden vectors. Offline WAV to WAV. | Test suite green; processed WAV measurably matches the analytic target |
| **2** | WASAPI exclusive render, WebView2 shell, IPC, parametric curve UI (1 to 20 bands), multi-resolution analyser | Audible EQ through the Momentum 5 |
| **3** | Measurement import, target curves, solver, residual display, auto-preamp | A real imported measurement produces a correct, non-clipping correction |
| **4** | Graphic view, loopback bridge, dynamic EQ, M/S routing, per-band solo and drive, linear phase with latency budget | System audio corrected end to end |
| **5** | CLAP/VST3 shell — **gated on a native toolchain that does not yet exist on this machine** | Plugin passes the identical golden vectors |

The implementation plan that follows this spec covers **Phase 1 only**. Later phases get
their own plans, written when their predecessors land.

---

## 11. Open items

None blocking Phase 1. Two items are deferred by design, not left undecided:

- **A Momentum 5 measurement does not yet exist** (Section 5.1). Phase 3 delivers the
  import path; the data arrives when it arrives, and the app behaves correctly without it.
- **The Phase 5 toolchain does not yet exist** (Section 2.1). Phase 5 does not start
  until MSVC or an equivalent is available; nothing in Phases 1 to 4 depends on it.
