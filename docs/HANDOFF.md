# Kontur — dev handoff

**Written:** 2026-10-01 · **Repo:** `%USERPROFILE%\Claude\Kontur` · **Branch:** `master`, no remote
**Read first:** `docs/superpowers/specs/2026-08-29-kontur-eq-design.md` (the spec is the authority),
then `docs/superpowers/plans/2026-09-05-kontur-phase-1-dsp-core.md`, then `docs/design/UI-HANDOVER.md`.

## What Kontur is

A Windows desktop parametric EQ, 1–20 bands, built around one promise: never lie about what the
filter delivers. Initial target headphone: Sennheiser Momentum 5 Wireless. Stack: .NET 9 engine +
WPF shell hosting WebView2 + plain HTML/JS UI. A plugin (CLAP/VST3) is Phase 5, gated on a native
toolchain this machine does not have.

## Done and committed (`8cbff2a`)

| Commit | What |
|---|---|
| `e23511b` `af71829` | Spec; bandpass corrected to `m1 = k` (was `m1 = 1` → peak gain = Q, 32 dB jump at Q 40) |
| `808adee` | UI design handover |
| `3c1727f` | **Phase 1 engine** — `src/Kontur.Dsp`, 64 tests green, `tools/Kontur.Offline` WAV CLI |
| `d2c6f18` `8cbff2a` | Design canvas (6 artboards) under `docs/design/canvas/`; seeded payload untracked |

Published canvas: https://claude.ai/code/artifact/df05d044-f0b0-4146-b4f7-2a18017975ea

**Verified, not assumed:** SVF vs independent RBJ oracle agrees to 1.34e-07 dB over 4 992
configurations (tolerance 0.01 dB). A real sweep through the CLI measured within 0.12 dB of the
advertised curve. Zero allocation on `ProcessBlock` and `MagnitudeDb` is asserted by test.

## Uncommitted in the tree — Phase 2 in progress

| Path | State |
|---|---|
| `src/Kontur.Audio/` | **Done, builds.** `Devices` (WASAPI enumerate + exclusive-format probe), `EqSampleProvider` (engine in the callback, NAudio 3 `Read(Span<float>)`), `KonturPlayer` (exclusive first, falls back to shared and reports which). TFM `net9.0-windows`. |
| `tools/Kontur.Offline/` | Moved to `net9.0-windows`, refs Kontur.Audio, new `devices` command (`DeviceProbe.cs`). Works. |
| `src/Kontur.App/` | **Untouched WPF template + WebView2 package.** Shell, bridge and UI NOT written. |
| `Kontur.sln` | Audio + App added. |
| `.gitignore`, `.ignore` | Changed by the **graft** tool (`/graft/` cache), not by Kontur work. Leave alone. |

Commit the audio layer as its own commit before starting the shell.

## Agreed scope for Phase 2 (Simon, 2026-09-06)

The UI is **three screens**: **Parametric**, **Correction**, **Graphic** — "Build them for real".
Linear-phase-cannot-deliver and No-measurement are *states* inside those screens, not screens.
Phase 2 also includes WASAPI output so the engine is audible.

## Next steps, in order

1. Commit `src/Kontur.Audio` + Offline changes.
2. Write the shell: `Kontur.App.csproj` (WinExe, `net9.0-windows`, `UseWPF`, copy `ui\**` to output),
   `MainWindow` hosting WebView2 with a virtual host `https://kontur.local/` → `ui/`, and `Bridge.cs`.
3. Bridge protocol (JSON over `PostWebMessageAsJson`):
   - in: `ready`, `setBand {index, band:{type,freq,gain,q,slope,routing,enabled,bypassed,soloed}}`,
     `setBandCount {n}`, `setPreamp {db}`, `autoPreamp`, `setBypass {on}`, `devices`,
     `play {path, deviceId}`, `stop`
   - out: `state` (composite curve + per-band curves + params + mode/latency), `devices`, `meters`, `error`
   - **Rule: the UI never computes a curve.** It asks the engine, so the drawn curve and the audible
     curve are the same object.
4. Build `src/Kontur.App/ui/index.html`: lift tokens, layout and component CSS from
   `docs/design/canvas/*.dc.html`; Parametric first (drag node → `setBand` → redraw from `state`),
   then Graphic, then Correction.
5. Run the app, drag a node, play a file through the Realtek output, confirm audible change.
6. Modernise NAudio: `WasapiOut` → `WasapiPlayerBuilder`, `MMDevice.AudioClient` → `CreateAudioClient()`
   (currently 7 obsolete warnings; the new API brings MMCSS priority and IAudioClient3 low latency).

## Facts about this machine that bite

- **SDK by absolute path:** `%USERPROFILE%\Claude\tools\dotnet\dotnet.exe` (9.0.315,
  runtime 9.0.17 incl. `WindowsDesktop.App`). **Never set `DOTNET_ROOT`** — it broke every system .NET app before.
- **System .NET has 8.0.30 and 10.0.10, no 9.** Built `.exe` apphosts fail to launch; run the `.dll`
  via the portable `dotnet.exe`, or publish self-contained for release:
  `dotnet publish <proj> -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true`
- `dotnet run` sets cwd to the project folder — pass absolute paths.
- NAudio 3.0.1: WASAPI types only resolve under a `*-windows` TFM.
- No admin rights, no MSVC/CMake/Rust. WebView2 runtime 151 present.
- GateGuard hook blocks the first Bash/Write/Edit per file each session: state facts, then retry.
- Bash heredocs choke on apostrophes in C# comments: write a Python generator with the Write tool,
  then run it.

## Audio devices as measured 2026-09-06

| Endpoint | Exclusive |
|---|---|
| Headphones (MEGABOOM 3) — default, Bluetooth | 44.1 kHz / 16-bit only |
| Speakers (Realtek) | up to 192 kHz / 24-bit |
| **Momentum 5** | **No render endpoint** — paired for Hands-Free/AVRCP only. Connect via **USB-C** to get a 96 kHz/24-bit exclusive endpoint. |

## Open items

- No verified Momentum 5 frequency-response measurement exists publicly; the correction screen
  must show the honest empty state until one is imported. Never ship a fabricated curve.
- No git remote configured — nothing pushed. Ask Simon before creating one.
- Spec §8.2 click-free/parameter-smoothing test deferred to when live dragging exists (Phase 2).
