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
