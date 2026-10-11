# Codex log

Append-only. Newest entry at the bottom. Template and rules: `docs/CODEX_HANDOVER.md` section 6.

## 2026-10-04 — handover from Claude — no PR (pushed to master)
Changed: added `AGENTS.md`, `docs/CODEX_HANDOVER.md`, this log, `scripts/codex-setup.sh`,
`scripts/check.sh`, `.gitattributes` (`*.sh` LF); the 20-band fit timing test became a hang guard.
Decided: work goes through one PR per task — so Simon sees each change and Claude can review on return.
PROVEN: Ubuntu 24.04 container with internet -> `codex-setup.sh` -> "codex-setup: done"
PROVEN: fresh container, `--network none`, no ICU, no node -> `check.sh` build and DSP tests green after the timing fix
PROVEN: offline `dotnet publish -r win-x64 --self-contained -p:PublishSingleFile=true` from Linux -> `Kontur.exe` + `ui/`; that exe launched on the Windows machine (no system .NET 9), page on https://kontur.local, engine state received, fonts loaded
PROVEN: `node --check` on each `ui/*.js` copied to `.mjs` -> all parse; a deliberately broken file is rejected
UNVERIFIED (needs Windows): nothing new beyond the above.
Mutation check: n/a (no engine change).
Open: none. Start at T1.

## 2026-10-07 — T2 Crossfade solo, enable, bypass-per-band and type changes — Claude, branch `claude/t2-crossfade` (based on master, not on T1)
Changed: `EqEngine` keeps a second `EqBand` per slot. A structural change - type, slope, routing, or whether the band is heard (enable, per-band bypass, solo, band count) - swaps the running band into the fade-out slot, where it keeps its state, and fades the target in over 5 ms, equal-gain. Audibility is now the applied state, decided in `Advance`, not read from the targets mid-block. New `CrossfadeTests`.
Decided: the band switched in starts from rest (`Reset`) - because a band that resumes its old state replays old audio; a Q 16 bell rings for 51 ms, ten fade lengths.
Decided: a structural change that arrives during a fade waits for it to end (at most 5 ms) - because restarting drops the old filter's remaining share in one sample, which is the click.
Decided: "remove band" and "add band" (band count) are audibility changes and fade like enable.
PROVEN: `dotnet build Kontur.sln -warnaserror` -> 0/0; `dotnet test Kontur.sln` (Windows) -> Audio 5/5, Dsp 119/119
PROVEN: bound per case = 1.25 x (w*max(aOld,aNew) + (aOld+aNew)*pi/(2*fade)), derived like `SmoothingTests`; all ten structural cases stay under it smoothed and exceed it unsmoothed
Mutation check (script, each mutation alone, then restored): restart mid-fade -> `ToggleInsideARunningFade_WaitsInsteadOfRestarting` red; equal-power -> `FadeBetweenIdenticalOutputs_IsTransparent` red; no `Reset` of the new band -> `BandSwitchedBackIn_NeverReplaysOldAudio` red; fade that never reaches 1 -> that test and `SettledEngine_IsBitIdenticalToAnUnsmoothedOne` red; no fade at all -> seven structural cases + the toggle test red.
Mutation note: with no fade, the three turn-on cases (enable, unsolo, add band) stay green - a band switched in from rest is already click-free on a sine; their unsmoothed comparison fails because the old engine resumed stale state. Those cases guard the reset; the fade is the extra margin.
UNVERIFIED (needs Windows, by ear): toggling solo/enable/type while music plays through the app.
Open: none.

## 2026-10-11 - Reset during a structural crossfade - Codex, PR #2
Changed: `EqEngine.Reset()` clears signal history in both the active and fade-out filter banks.
Decided: preserve the running fade and queued targets. Reset clears signal history; snapping audibility alone could apply target audibility before a queued structural configuration has been installed.
PROVEN: baseline `dotnet test Kontur.sln` passed on Windows using `~/Claude/tools/dotnet/dotnet.exe` (SDK 9.0.315).
PROVEN: `dotnet test tests/Kontur.Dsp.Tests --filter FullyQualifiedName~ResetDuringAFade` failed against the original Reset implementation for both disable and filter-type changes, then passed with the fix. Silence after Reset remains exact silence through and beyond the fade.
PROVEN: `dotnet build Kontur.sln -nologo -v quiet -warnaserror` and `dotnet test Kontur.sln --no-build -nologo -v minimal` passed on Windows, including the Audio tests and existing allocation guards.
PROVEN: every `src/Kontur.App/ui/*.js` module parsed with `node --check` after copying to `.mjs` outside the checkout.
Mutation check: the original implementation is the failing control for the new regression test; no unrelated production code was mutated.
UNVERIFIED: playback and switching controls by ear in the running app. No release or merge performed.
Open: rerun Kody with the configured free model and evaluate compatible free alternatives under the existing privacy settings.
