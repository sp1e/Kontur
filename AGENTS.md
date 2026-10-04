# AGENTS.md — Kontur

Kontur is a Windows desktop parametric/graphic EQ (.NET 9 engine, WPF shell hosting WebView2, plain
HTML/JS UI) built around one promise: **never lie about what the filter delivers**.

**Read before any change, in this order:**
1. `docs/CODEX_HANDOVER.md` — current state, task backlog with acceptance criteria, rules of the handover.
2. `docs/superpowers/specs/2026-08-29-kontur-eq-design.md` — the spec. It is the authority.
3. `docs/HANDOFF.md` — history, decisions taken, deviations from the spec and why.
4. `docs/handoffs/codex-log.md` — what earlier Codex tasks did. Append to it; never rewrite it.

## Commands (Linux / Codex Cloud)

| What | Command |
|---|---|
| Environment setup (needs internet, run once) | `bash scripts/codex-setup.sh` |
| **Gate before every commit** | `bash scripts/check.sh` |
| One test class | `dotnet test tests/Kontur.Dsp.Tests --filter SmoothingTests` |

`check.sh` builds every project (Windows targets compile via `EnableWindowsTargeting`, warnings
are errors) and runs `Kontur.Dsp.Tests` plus a parse check of `src/Kontur.App/ui/*.js`.

**What Linux cannot prove** — never report these as passed from a container:
- `tests/Kontur.Audio.Tests` (needs the Windows Desktop runtime; aborts on Linux)
- anything at runtime in the app: WebView2, the UI in a window, WASAPI playback, devices

Write such work as **UNVERIFIED (needs Windows)** in the log and the PR. Claude or Simon verifies
it on the Windows machine.

The agent phase has no internet: you cannot add NuGet packages (restore would fail). Write the
code yourself — e.g. an FFT — or stop and ask in the PR.

## Rules that are not up for interpretation

1. **No fabricated measurements.** No verified Sennheiser Momentum 5 frequency response exists.
   Never ship, embed or "approximate" one, and no Harman or other target without verified source
   data. Test data is synthetic, built from known bands, and named `SYNTHETIC`.
2. **The UI never computes curves.** Every curve the page draws comes from the engine through the
   `state` message (`StateWriter`). JS formats and draws; it does no DSP.
3. **Audio thread: zero allocation, no locks.** The UI publishes an immutable `ChainState`; the
   audio thread swaps it in per block (`EqChain`). Allocation tests assert 0 bytes — keep them green
   and add one for any new process-path code.
4. **Smoothing only where audio runs.** `EqEngine.Smoothing` is on in `EqChain`, off in the curve
   engines in `EqSession`, so plotted curves are always the target, never a mid-glide state.
5. **Filter state survives coefficient updates.** `EqBand.SetParameters` must not reset the SVF
   integrators (that is why the TPT SVF was chosen). `SmoothingTests` catches a regression.
6. **Do not "simplify" proven forms.** Bandpass `m1 = k` normalisation, the RBJ golden vectors,
   equal-gain (not equal-power) crossfades — each is documented in the spec or `HANDOFF.md` with
   the measurement that decided it.
7. **Tests prove they can fail.** A threshold is derived from the spec or the physics, not tuned
   to pass, and a new test is shown to fail against a deliberately broken version (unsmoothed,
   reset re-added, ...) before it is trusted. Say in the log how you showed it.
8. **Honest UI.** If the app falls back (shared mode, bands it cannot deliver, a fit that leaves
   error), it says so in plain words. Never a silent downgrade.
9. **No network from the page.** Fonts are bundled; the page loads nothing off `https://kontur.local/`.
   Do not add CDNs, analytics or remote assets.
10. **Nothing public without Simon's explicit yes:** no publishing to sp1e.se, no releases, no
    changing repo visibility, no force-push, no history rewrite.

## Git

- Repo `sp1e/Kontur` (private), default branch `master`.
- One task per branch `codex/<task-id>-<slug>`, one PR to `master`. Base every task on `master`;
  if it needs an unmerged PR, say so in the PR and stop rather than stacking guesses.
- Conventional commits (`feat(dsp):`, `fix(app):`, `test:`, `docs:`); the body says *why*.
- Every PR appends a dated entry to `docs/handoffs/codex-log.md` and, when a backlog task is done,
  ticks it in `docs/CODEX_HANDOVER.md` and `docs/HANDOFF.md`.
- Docs: write measured facts with their date and the command that produced them. Do not hardcode
  counts (tests, commits) in prose — they go stale with the next commit.

## Layout

```
src/Kontur.Dsp        net9.0          filters, engine, graphic bank, measurement, solver (runs on Linux)
src/Kontur.Audio      net9.0-windows  EqChain, WASAPI player, devices (compiles on Linux, runs on Windows)
src/Kontur.App        net9.0-windows  WPF + WebView2 host, session, bridge; ui/ = ES modules, no build step
tests/Kontur.Dsp.Tests                xunit, golden vectors vs an RBJ oracle in Reference/
tests/Kontur.Audio.Tests              Windows only
tools/Kontur.Offline                  WAV in -> WAV out, device probe (Windows)
```
