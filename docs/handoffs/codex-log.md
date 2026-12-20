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

## 2026-10-07 — T1 Windows CI and the portable build — Claude (Codex had not started; no branches, no PRs)
Changed: `src/Kontur.App/Properties/PublishProfiles/win-x64.pubxml` (Release, win-x64, self-contained,
single file with native libs inside, no symbols, no package docs); `.github/workflows/windows.yml`
(build with warnings as errors, `dotnet test Kontur.sln` incl. Kontur.Audio.Tests, publish, folder check, artifact `Kontur-win-x64`).
Decided: no `EnableCompressionInSingleFile` — it took Kontur.exe from 172 MB to 75 MB, but every start would pay to decompress, and the T7 installer compresses the download anyway.
Decided: the workflow fails when the publish folder holds anything but `Kontur.exe` and `ui/` — a stray .pdb or loose native dll is a packaging regression, not something to ship.
PROVEN: `dotnet publish src/Kontur.App -p:PublishProfile=win-x64` (Windows, SDK 9.0.315) -> folder holds exactly `Kontur.exe` (172 MB) + `ui/`
PROVEN: `dotnet build Kontur.sln -c Release -warnaserror` -> 0 warnings, 0 errors; `dotnet test Kontur.sln -c Release --no-build` -> Audio 5/5, Dsp 104/104
PROVEN: the folder-check script -> passes on the real folder, fails with an added `Kontur.pdb`, fails with `ui/index.html` removed
PROVEN: workflow parses as YAML (PyYAML), seven steps
UNVERIFIED: the first CI run (it starts when the branch is pushed / the PR opens). The profile form of the publish from Linux (forward-slash PublishDir chosen for it; the flag form was proven 2026-10-04).
UNVERIFIED (machine, not build): launch time. On 2026-10-07 every process start on this machine took ~30 s (`cmd /c exit` 36 s), the unchanged 2026-10-02 Debug build included; a launch timing taken today says nothing about Kontur.
Mutation check: the folder check, as above. No engine change.
Open: Simon decides by merging — Windows runner minutes count double on a private repo.

## 2026-10-07 — PAUSED (Simon: "pausa dev här", machine semi-hung)
Done: T1 committed locally on `claude/t1-windows-ci` (c3e29ac), gate green on Windows. Not pushed, no PR.
NOT APPROVED: the first CI run and the Linux profile publish never ran. No new work started.
Resume at: Simon says "fortsätt dev" -> his yes for push + PR of T1, then T2 on its own branch.

## 2026-12-20 — README and cleanup before the repo goes public — Claude
Changed: new `README.md`; personal folder paths in the docs replaced with `%USERPROFILE%`; "private" removed from the repo notes. No source code changed.
PROVEN: `dotnet build Kontur.sln -warnaserror` -> 0 warnings, 0 errors; Dsp 104/104, Audio 5/5 (Windows, SDK 9.0.315)
PROVEN: `dotnet publish src/Kontur.App -p:PublishProfile=win-x64` -> `Kontur.exe` + `ui/`
Mutation check: n/a (no engine change).
Open: the T2 pull request conflicts with `master` and waits for Simon.

## 2026-12-20 — Switching `Smoothing` while the engine runs — Claude, branch `claude/fix-smoothing-toggle`
Changed: `EqEngine.Smoothing` has a setter that lands bands, preamp, audibility and bypass on their targets when the value changes. Four new tests in `CrossfadeTests`.
Why: a review finding on the T2 pull request. The immediate path never updates the applied audibility, so turning smoothing on made the engine treat a sounding band as silent and fade it in from dry.
Scope: the app was not affected. `EqChain` sets `Smoothing` when it creates the engines and never changes it.
Decided: the setter keeps filter memory, because clearing it would itself change the output of a settled engine.
PROVEN (before the fix): a 100 Hz, +12 dB bell stepped 1.490 in one sample when smoothing went on, against a bound of 0.065. Turning it off mid-glide left the curve at 4.23 dB where the target is -6.69 dB. Off and on during a bypass fade left the signal partly wet.
PROVEN: `dotnet build Kontur.sln -warnaserror` -> 0/0; Dsp 125/125, Audio 5/5 (Windows, SDK 9.0.315)
Mutation check (each alone, in a copy): no `SnapAll` -> `SmoothingTurnedOnMidStream_ChangesNothing` and `SmoothingTurnedOffMidGlide_LandsOnTheTarget` red; no `_wet` line -> `SmoothingToggledDuringABypassFade_StaysDry` red; `Reset` added -> `SmoothingTurnedOnMidStream_ChangesNothing` red; an allocation added -> `TogglingSmoothing_AllocatesNothing` red.
UNVERIFIED: nothing by ear; the app never takes this path.
Open: none.
