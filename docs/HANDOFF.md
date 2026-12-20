# Kontur — dev handoff

**Updated:** 2026-10-04 · **Repo:** `%USERPROFILE%\Claude\Kontur`, remote `sp1e/Kontur` · **Branch:** `master`

> **2026-10-04: Codex owns development** until Claude's weekly quota resets. Its rules are in
> `AGENTS.md`, its state and backlog in `docs/CODEX_HANDOVER.md`, its work in
> `docs/handoffs/codex-log.md`. Claude on return: read the log, review the PRs, verify on Windows
> everything marked UNVERIFIED.
**Read first:** `docs/superpowers/specs/2026-08-29-kontur-eq-design.md` (the spec is the authority),
then `docs/superpowers/plans/2026-09-05-kontur-phase-1-dsp-core.md`, then `docs/design/UI-HANDOVER.md`.

## What Kontur is

A Windows desktop parametric EQ, 1–20 bands, built around one promise: never lie about what the
filter delivers. Initial target headphone: Sennheiser Momentum 5 Wireless. Stack: .NET 9 engine +
WPF shell hosting WebView2 + plain HTML/JS UI. A plugin (CLAP/VST3) is Phase 5, gated on a native
toolchain this machine does not have.

## State (2026-10-01): Phase 2 built and verified in the running app

| Commit | What |
|---|---|
| `38526a9` `0bba0f6` | Spec; bandpass corrected to `m1 = k` |
| `d6d7991` | UI design handover |
| `34fb674` | Phase 1 engine, 64 tests |
| `4289dbb` `85f6e35` | Design canvas under `docs/design/canvas/` |
| `15dae08` | `Kontur.Audio`: WASAPI enumerate + exclusive probe, player with shared fallback |
| `b70ef5d` | Graphic bank (10/15/20/31), measurement parser, AutoEq/APO preset import, residual stats |
| `fe0c90a` | Lock-free `EqChain` (UI publishes immutable `ChainState`, audio thread swaps it in per block), looping |
| `a204776` | APO preset export with lossless round trip |
| `6dae09d` | Graphic fit on a dense grid (centre-matching rippled) |
| `5fe2baf` | **WebView2 shell + three screens** |

Tests at that commit: `Kontur.Dsp.Tests` 88, `Kontur.Audio.Tests` 5, all green. (Later steps below add their own.)

**Verified in the running app** (driven over CDP, see below): add bands by double-click, drag a
node, Q by scroll, undo = one step per gesture, redo, parametric-to-graphic transfer, a synthetic
measurement restored from the session with residual stats, playback of -45 dBFS synthetic noise
with meters and an honest shared-mode notice.

## How the pieces fit

- `src/Kontur.App/Session/EqSession.cs` - UI-thread model. Every edit replaces an immutable
  `Snapshot`; two private engines mirror it so plotted curves come from the same filter code.
- `src/Kontur.App/Bridge/MessageBridge.cs` - validates page messages, edits the session,
  publishes `ChainState` to the audio thread, then posts `state` to the page.
- `src/Kontur.App/Bridge/StateWriter.cs` - the `state` / `hello` JSON. NaN goes out as null.
- `src/Kontur.App/ui/` - plain ES modules, no build step: `app.js` (bar, tabs, keys, drop),
  `plot.js`, `parametric.js`, `graphic.js`, `correction.js`, `bridge.js`, `fmt.js`.
- Session file: `%APPDATA%\Kontur\session.json`. WebView2 profile: `%LOCALAPPDATA%\Kontur\WebView2`.

## Running and driving it

```bash
cd src/Kontur.App/bin/Debug/net9.0-windows
WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS="--remote-debugging-port=9333" ../../../../../../tools/dotnet/dotnet.exe Kontur.dll
```

With the port open, `http://127.0.0.1:9333/json` lists the page; a small Node CDP client
(`Runtime.evaluate`, `Input.dispatchMouseEvent`, `Page.captureScreenshot`) drives it. Pixel
clicks through the desktop are unreliable here - display scaling moves the window.

## Next steps, in order

1. ~~Modernise NAudio~~ DONE 2026-10-01: `WasapiPlayerBuilder` (MMCSS "Pro Audio", capability
   check before `Init`), `CreateAudioClient()` disposed per use, `CS0618` suppression removed. The
   status bar now shows the format the device receives (`player.format`) and the granted buffer.
2. ~~Parameter smoothing~~ DONE 2026-10-01. Root cause of drag clicks was `EqBand.Rebuild()` calling
   `Reset()` on every coefficient update; state is now kept (reset only on rate change / newly used
   sections). `EqEngine.Smoothing` (on in `EqChain`, off for curve engines): 20 ms one-pole on log f,
   log Q and dB, recomputed per 64 samples; preamp per sample; bypass 5 ms raised-cosine
   **equal-gain** crossfade (deliberate deviation from the spec's equal-power: wet/dry are
   correlated, equal-power bumps +3 dB). Type/slope/routing/enable/solo still switch instantly.
   `SmoothingTests` (8) carry thresholds derived from tau and prove each can fail unsmoothed;
   mutation-checked (re-adding `Reset()` and an instant glide both turn tests red).
3. ~~Bundle the fonts~~ DONE 2026-10-02: `ui/fonts/` (Fontsource latin subsets, OFL 1.1 licences
   alongside, 184 KB), `ui/fonts.css`. Verified in the app: all three faces load from
   `kontur.local`, zero off-origin requests.
4. ~~Correction auto-fit~~ DONE 2026-10-02: `Kontur.Dsp.Measurement.AutoFit` (spec 6): stagewise
   greedy seed + Levenberg-Marquardt, box constraints, shelves in slots 1/N from 3 bands, taper
   8-16 kHz, accepts only cost-lowering steps (so N never fits worse than N-1). `AutoFitTests` (8):
   recovery, monotonic N=1..20, taper, bounds, determinism, auto-preamp, timing (20 bands ~1.5 s,
   hence `Task.Run` in the bridge). UI: "Fit bands" + count on the Correction screen, message
   `autoFit {n}`; one undo step; preamp set after. Verified in the app on the synthetic file:
   RMS 3.33 -> 0.03 dB with 8 bands. Also fixed: `SuggestedPreampDb` rounded to nearest and could
   leave +0.03 dB; it now rounds toward headroom (peak -0.07 dB after the fit).
5. Self-contained single-file publish + installer. **Handed to Codex as T1 (portable build + Windows CI)
   and T7 (installer).** Proven 2026-10-04: an offline publish from Linux runs on this machine.
   - [x] T1 (2026-10-07, Claude — Codex had not started): publish profile `win-x64` and
     `.github/workflows/windows.yml` (build, every test project, publish, artifact `Kontur-win-x64`).
   - [ ] T7 installer.
6. Publish Kontur on sp1e.se with a matching icon (Simon, 2026-10-01). Follow the `sp1e-site` skill; needs step 5's build as the download.

## Facts about this machine that bite

- **SDK by absolute path:** `%USERPROFILE%\Claude\tools\dotnet\dotnet.exe` (9.0.315,
  runtime 9.0.17 incl. `WindowsDesktop.App`). **Never set `DOTNET_ROOT`** — it broke every system .NET app before.
- **System .NET has 8.0.30 and 10.0.10, no 9.** Built `.exe` apphosts fail to launch; run the `.dll`
  via the portable `dotnet.exe`, or publish self-contained for release:
  `dotnet publish src/Kontur.App -p:PublishProfile=win-x64` → `src/Kontur.App/bin/publish/win-x64/`
  (`Kontur.exe` + `ui/`, nothing else).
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
| **Momentum 5** | 2026-09-06: no render endpoint. 2026-10-01: present as `Headphones (SPs MOMENTUM 5)`, default device. **Exclusive accepted at 48 kHz / 16-bit only over Bluetooth**, verified in playback after the WasapiPlayer move. The old player probed exclusive at 24-bit only and therefore fell back to shared. Exclusive locks other apps out of the headphones while Kontur plays. |

## Open items

- No verified Momentum 5 frequency-response measurement exists publicly; the correction screen
  must show the honest empty state until one is imported. Never ship a fabricated curve.
- Remote: `sp1e/Kontur`, created 2026-10-01 and made ready for public reading 2026-12-20. Push with `GH_TOKEN=$(gh auth token --user sp1e)`
  and `-c credential.helper= -c "credential.helper=!gh auth git-credential"`; push as `sp1e` even when another gh account is active.
- ~~Solo and band enable/type changes are not crossfaded yet~~ DONE 2026-10-07 (T2): type, slope,
  routing and audibility (enable, per-band bypass, solo, band count) crossfade per band over 5 ms,
  equal-gain, with a second `EqBand` per slot; the band switched in starts from rest. `CrossfadeTests`.
