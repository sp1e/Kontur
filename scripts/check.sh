#!/usr/bin/env bash
# The gate before every commit, on Linux (Codex Cloud). Builds every project - Windows targets
# compile through EnableWindowsTargeting - and runs everything that can run off Windows.
#
# NOT covered here, and never to be reported as passed from Linux:
#   - tests/Kontur.Audio.Tests (needs the Windows Desktop runtime)
#   - the app itself: WebView2, WASAPI playback, the UI in a real window
# On Windows the full gate is:  tools\dotnet\dotnet.exe test Kontur.sln
set -euo pipefail
cd "$(dirname "$0")/.."

# shellcheck disable=SC1090
[ -f "$HOME/.kontur-env.sh" ] && . "$HOME/.kontur-env.sh"

echo "== build (all projects, warnings are errors)"
dotnet build Kontur.sln -nologo -v q -warnaserror -p:EnableWindowsTargeting=true

echo "== Kontur.Dsp.Tests"
dotnet test tests/Kontur.Dsp.Tests --no-build -nologo -v q

echo "== UI modules parse"
if command -v node >/dev/null 2>&1; then
  tmp="$(mktemp -d)"
  for f in src/Kontur.App/ui/*.js; do
    cp "$f" "$tmp/$(basename "$f" .js).mjs"
    node --check "$tmp/$(basename "$f" .js).mjs"
  done
  rm -rf "$tmp"
  echo "ui: all modules parse"
else
  echo "!! SKIPPED: node not found - UI modules were NOT checked"
fi

echo "== not run on Linux: Kontur.Audio.Tests, the app. Say so in the log."
