# Kontur — handover to Codex

**Written:** 2026-10-04 by Claude (Claude Code), for Codex working in the cloud.
**Why:** Claude's weekly quota is spent. Codex owns development until Claude resumes; then Claude
reads `docs/handoffs/codex-log.md`, reviews the open PRs and verifies on Windows what Linux could not.
**Owner:** Simon. He merges PRs. He does not want to be asked things a careful engineer can
decide — decide, write the decision and its reason in the log, move on. Stop and ask (in the PR)
only for the items marked *Simon decides* below.

`AGENTS.md` holds the rules. This file holds the state and the work.

---

## 0. First fifteen minutes

1. Read `AGENTS.md`, then spec sections 4, 6, 7 and 8
   (`docs/superpowers/specs/2026-08-29-kontur-eq-design.md`).
2. Run `bash scripts/check.sh`. Expected: build with no warnings or errors, every
   `Kontur.Dsp.Tests` test passing, all UI modules parsing. **If it fails before you have changed
   anything, stop:** log the failure and the environment, do not code around it.
3. Take the first unticked task in section 4. One task, one branch, one PR.

---

## 1. State on 2026-10-04

Kontur is past the spec's Phase 3 and partway into Phase 4 — but one Phase 2 item (the analyser)
is still missing. Everything below is **proven** unless it says otherwise; the proof column says how.

| Area | What exists | Proven by |
|---|---|---|
| DSP core | TPT SVF (Simper); bell, low/high shelf, low/high cut, notch, band-pass, tilt, all-pass; Butterworth cuts 6–96 dB/oct; L/R/M/S routing; solo; preamp | Golden vectors against an RBJ oracle; zero-allocation tests |
| Smoothing | 20 ms one-pole glide of log f, log Q and dB per 64-sample block; per-sample preamp glide; 5 ms equal-gain bypass crossfade; 5 ms equal-gain per-band crossfade for type, slope, routing and audibility (T2, 2026-10-07, `CrossfadeTests`) | `SmoothingTests`; mutation-checked (re-adding `Reset()` and an instant glide both turn tests red) |
| Graphic bank | 10/15/20/31 bands, exact base-2 centres (ISO labels only), constant-Q, ±12 dB, dense least-squares fit | `GraphicTests` |
| Measurement | AutoEq CSV, REW, generic two-column, `;` + decimal comma; rejects rather than guesses | `MeasurementTests` |
| Presets | Equalizer APO / AutoEq `ParametricEQ.txt` import and export, lossless round trip | `PresetRoundTripTests` |
| Correction | Targets flat / tilt / imported; alignment 300 Hz–3 kHz; residual RMS and worst over 20 Hz–10 kHz | Tests + in the running app |
| Auto-fit (spec 6) | Stagewise seed + Levenberg–Marquardt, box constraints, shelves in slots 1 and N from three bands, 8–16 kHz taper, never worse with more bands | `AutoFitTests`; in the app a synthetic file went 3.33 → 0.03 dB RMS with 8 bands |
| Audio | Lock-free `EqChain`; `WasapiPlayerBuilder`, exclusive first with an honest shared fallback; status shows the format the device receives | Windows only: `Kontur.Audio.Tests`; playback through Momentum 5 in exclusive mode, 48 kHz / 16-bit (2026-10-01) |
| App | WPF + WebView2 on `https://kontur.local/`; Parametric, Graphic and Correction screens; undo per gesture; A/B; session save | Driven over CDP in the running app (2026-10-01/02) |
| Fonts | Bundled, OFL; the page makes no off-origin request | Checked in the app (2026-10-02) |
| Portable build | `dotnet publish src/Kontur.App -p:PublishProfile=win-x64` (add `-p:EnableWindowsTargeting=true` on Linux). The flag form `-r win-x64 --self-contained -p:PublishSingleFile=true` was proven **from Linux, offline** after `codex-setup.sh`; the profile form is proven on Windows only | 2026-10-04: the Linux-built `Kontur.exe` launched on the Windows machine, which has no system .NET 9; page loaded, engine answered, fonts loaded |
| Cloud setup | `scripts/codex-setup.sh` + `scripts/check.sh` | 2026-10-04: setup in a plain Ubuntu 24.04 container with internet, then the gate in a fresh container with `--network none`, no ICU, no node |

**Not built:** the analyser (spec 4.7, a Phase 2 item);
natural and linear phase (4.4); saturation and oversampling (4.5); a preview with fit error before
the graphic view takes over the parametric curve (7.2); Alt+wheel fine Q and the right-click type
menu (7.1; fine Q is on Shift today); the loopback bridge and dynamic EQ (Phase 4); an installer;
the sp1e.se page.

---

## 2. How the code fits together

**DSP (`src/Kontur.Dsp`, runs anywhere)**
- `SvfCoefficients.For(type, f, gainDb, q, fs)` — the spec 4.1 table. `MagnitudeDb` evaluates it.
- `EqBand` — up to eight cascaded sections, separate L/R state. `SetParameters` keeps state.
- `EqEngine` — band list, routing, global solo, preamp, `Smoothing`, `MagnitudeDb`, `AutoPreampDb`.
  Capacity 20 (parametric) or 31 (graphic, via the capacity constructor).
- `GraphicBands`, `GraphicFit`; `Measurement/`: `MeasurementParser`, `PresetParser`,
  `PresetWriter`, `ResponseCurve` (log-interpolated, NaN outside the measured span), `Correction`,
  `AutoFit`.

**Audio (`src/Kontur.Audio`, Windows)**
- `EqChain` — `Publish(ChainState)` on the UI thread (`Volatile.Write`); `Process` on the audio
  thread swaps it in with `Interlocked.Exchange` at block start and recomputes only changed bands.
  Parametric runs before graphic.
- `EqSampleProvider` (taps peaks for meters), `LoopingReader`, `KonturPlayer`, `Devices`.

**App (`src/Kontur.App`, Windows)**
- `Session/EqSession` — UI-thread model. Every edit replaces an immutable `Snapshot`. Two private
  curve engines (`Smoothing` off) mirror it, so plotted curves come from the same filter code.
  Undo/redo one step per gesture: the page sends `beginGesture` on pointerdown, then `live:true`
  edits that push no undo.
- `Bridge/MessageBridge` — validates every page message, edits the session, publishes `ChainState`,
  posts `state`. A top-level catch turns any exception into an `error` message, never a crash.
- `Bridge/StateWriter` — `hello` and `state` JSON. NaN goes out as `null`.
- `MainWindow` — WebView2 virtual host `https://kontur.local/` → `ui/`; off-origin navigation is
  cancelled; 33 ms meter timer; 2 s autosave to `%APPDATA%\Kontur\session.json`.
- `ui/` — ES modules, no build step. `bridge.js` (`send`, `sendLive` coalesced per animation frame,
  `flush`, `sendFiles`); each screen module exports `mount`, `render`, `layers`; `plot.js` draws.

**Messages.** Page → host: `ready beginGesture setBand addBand removeBand setBandCount
resetParametric setPreamp autoPreamp setBypass undo redo switchSlot setGraphicResolution
setGraphicGain graphicReset graphicFromParametric importMeasurement clearMeasurement autoFit
setTarget importTarget importPreset exportPreset devices setDevice openAudio play stop setLoop
setScreen drop`. Host → page: `hello state devices meters error notice`. Fields: read
`MessageBridge.Route` and `StateWriter`, which are short. A new message goes in both and in this list.

---

## 3. Environment

**Cloud (you).** `scripts/codex-setup.sh` installs the .NET 9 SDK under `~/.dotnet` (the base
image has no .NET), writes `~/.kontur-env.sh` and sources it from `~/.bashrc`, restores every
project including the win-x64 publish, and builds once. The agent phase has no internet, so no new
NuGet packages. Every `dotnet` command that touches a Windows project needs
`-p:EnableWindowsTargeting=true`. `dotnet test Kontur.sln` aborts on Linux at the Audio tests —
use `check.sh`.

**Simon's Windows machine (for whoever runs there; not you in the cloud).**
- SDK by absolute path: `%USERPROFILE%\Claude\tools\dotnet\dotnet.exe`. The system has
  .NET 8 and 10, no 9. **Never set `DOTNET_ROOT` globally** — it broke every system .NET app.
  A Debug `Kontur.exe` therefore needs `DOTNET_ROOT` set for that one process, or run `Kontur.dll`
  through the portable `dotnet.exe`.
- Drive the running app over CDP: start it with
  `WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS=--remote-debugging-port=9333`, then
  `http://127.0.0.1:9333/json` lists the page. Pixel clicks through the desktop are unreliable
  (display scaling); evaluate JS and post messages instead.
- No admin rights. No MSVC, CMake or Rust.

---

## 4. Backlog, in order

Tick a task here and in `docs/HANDOFF.md` when its PR is ready. Where a task says UNVERIFIED,
the PR says so in its title: `[needs Windows]`.

### T1 — Windows CI and the portable build (step 5a) ☑ (Claude, 2026-10-07)
*Why first:* it is the only way anything Windows-only gets run before Claude is back.
- `.github/workflows/windows.yml` on `windows-latest`: setup-dotnet 9.0.x; `dotnet test Kontur.sln
  -c Release` (this runs `Kontur.Audio.Tests`); `dotnet publish src/Kontur.App -c Release -r win-x64
  --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true`;
  upload the folder as artifact `Kontur-win-x64`. Triggers: push to `master`, pull requests.
- Move the publish properties into a publish profile so the command is short and the same
  everywhere. Leave `.pdb` and the WebView2 `.xml` docs out of the artifact.
- Note in the PR if the workflow would cost Actions minutes; standard runners are free for a public repo. **Simon decides**
  by merging.
- *Acceptance:* `check.sh` green; workflow file valid YAML; a local `dotnet publish` with the
  profile produces `Kontur.exe` + `ui/`. You cannot see the first CI run — say so; Simon looks at
  the Actions tab after merge.

### T2 — Crossfade solo, enable, bypass-per-band and type changes (spec 4.6) ☑ (Claude, 2026-10-07)
Today `EqEngine.Advance()` snaps type, slope, routing, enable, per-band bypass and solo at once,
which clicks. Fade them over 5 ms, equal-gain (see the comment in `EqEngine.Run` for why not
equal-power). Pre-allocate whatever the fade needs (e.g. a second `EqBand` per slot) — the process
path stays allocation-free.
- *Acceptance:* tests in the style of `SmoothingTests`: the bound is derived from the fade length,
  the same change unfaded must break it, an allocation test covers the fading path, a fully
  settled engine is bit-identical to an unsmoothed one. Mutation-check and log how.

### T3 — Analyser core (spec 4.7) ☐
`src/Kontur.Dsp/Analysis/`. Write the FFT yourself (radix-2, real input; no packages). Three
concurrent windows (long / medium / short) spliced at fixed crossovers into one log-frequency
display curve; pre, post and delta; peak and RMS ballistics; slope compensation 0, 3, 4.5, 6 dB/oct
pivoting at 1 kHz. You choose window lengths and crossovers — derive them from the resolution
argument in 4.7 and write the derivation in the log.
- *Acceptance:* a synthetic sine reads its true level within a stated tolerance at, between and
  across bins and on both sides of each crossover; identical pre and post give a delta of exactly 0;
  slope compensation matches its formula exactly; white noise reads flat within a tolerance you
  derive; feeding samples allocates nothing.

### T4 — Graphic preview before it takes over (spec 7.2) ☐
Today `graphicFromParametric` fits and applies in one step. Spec: report the fit error **before**
the user commits. Add a preview message that returns proposed gains plus residual (RMS, worst, at)
without editing the session; the Graphic screen shows the proposed curve and faders with Apply and
Cancel. Apply stays one undo step.
- *Acceptance:* `check.sh` green; the residual comes from the engine, not JS (rule 2). Runtime
  behaviour **UNVERIFIED (needs Windows)**.

### T5 — Analyser into the app ☐ (after T3 is merged)
Pre and post taps in `EqSampleProvider` into a lock-free single-producer/single-consumer ring
(audio thread writes, UI thread reads); analyse on the UI side; send an `analyser` message on the
existing 33 ms meter tick; `plot.js` draws it behind the curves, distinguishable by more than hue
(7.3). A toggle per mode.
- *Acceptance:* `check.sh` green; an allocation test for the tap; **UNVERIFIED (needs Windows)**
  for everything on screen.

### T6 — Parametric interaction gaps (spec 7.1) ☐
Alt+wheel for fine Q (keep Shift working — Simon already uses it); right-click a node for the type
menu. **UNVERIFIED (needs Windows)**.

### T7 — Installer (step 5b) ☐ (after T1)
Per-user, no admin rights (Simon has none): Inno Setup with `PrivilegesRequired=lowest` or an
equivalent, built in CI from the T1 artifact. Start-menu entry, uninstaller, the matching icon.
**Simon decides** the icon if you cannot derive it from the design (`docs/design/`).

### T8 — Linear phase core (spec 4.4, tests 8.4) ☐ — stretch
In `Kontur.Dsp` only, not wired into audio: FIR length from the narrowest active band
(`N >= 4·fs / min(f0/Q)`, next power of two), achieved versus requested magnitude per band,
named under-delivered bands when a latency cap binds, hybrid fallback. The spec's worked example
(−12 dB, 100 Hz, Q 16) is the first test.

### Not for Codex
- **Step 6, Kontur on sp1e.se** — public; needs Simon's explicit yes, and Claude does it with the
  site's own tooling.
- The loopback bridge (spec 9) — needs live Windows audio to develop at all.
- Anything using a real headphone measurement, until one exists.
- Phase 5 (plugin) — gated on a native toolchain.

---

## 5. Decisions already taken — do not reopen without new evidence

- Equal-gain crossfades, not the spec's equal-power: wet and dry are correlated; equal-power bumps +3 dB.
- Exclusive mode first, shared as fallback, and the UI says which one it got.
- Preamp suggestions round toward headroom (round-to-nearest left +0.03 dB).
- Graphic centres are exact base-2 values; ISO numbers are labels only.
- Correction aligns over 300 Hz–3 kHz and scores over 20 Hz–10 kHz; the fit tapers out 8–16 kHz.
- Auto-fit replaces the parametric bands in one undo step and keeps an active graphic bank,
  fitting around it.
- No Harman target is shipped: no verified data.
- In-app text is English. Docs for Codex are English.

---

## 6. Handing back

Every PR appends to `docs/handoffs/codex-log.md`:

```
## YYYY-MM-DD — T<n> <title> — PR #<n>
Changed: <files / behaviour, two or three lines>
Decided: <decision> — because <reason>
PROVEN: <command> -> <result>   (one line each)
UNVERIFIED (needs Windows): <what, and how to check it>
Mutation check: <what you broke, which test went red>
Open: <questions for Simon or Claude, or "none">
```

When the quota runs out mid-task: commit what compiles to the branch, open the PR as a draft and
write the log entry with exactly where you stopped and what is next. Never leave work uncommitted.

---

## 7. Traps already met

- Wall-clock assertions flake in containers: a 5 s limit failed under the parallel suite where the
  same fit took 2.2 s alone (2026-10-04). Assert on behaviour; time only as a hang guard.
- Without ICU the .NET CLI aborts at start. `~/.kontur-env.sh` sets invariant globalization when
  ICU is missing.
- Restore must include the publish properties, or an offline publish fails on `ILLink.Tasks`.
- `state` NaN arrives as `null`; plot code must treat `null` as a gap.
- xunit runs test classes in parallel; the allocation tests measure per thread, so they are safe —
  keep it that way (`GC.GetAllocatedBytesForCurrentThread`).
- C# comments with apostrophes break Bash heredocs; write files with an editor, not `cat <<EOF`.
