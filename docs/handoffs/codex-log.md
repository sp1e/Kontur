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
