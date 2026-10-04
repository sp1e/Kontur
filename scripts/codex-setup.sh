#!/usr/bin/env bash
# Linux container setup for Codex Cloud (or any Linux CI). Run once, with internet, before the
# agent phase - the agent phase has no internet by default, so everything NuGet needs is
# restored here.
#
# NEVER run this on Simon's Windows machine. It installs a .NET SDK under ~/.dotnet and points
# DOTNET_ROOT at it; on that machine a global DOTNET_ROOT broke every system .NET app.
set -euo pipefail
cd "$(dirname "$0")/.."

DOTNET_DIR="$HOME/.dotnet"
ENV_FILE="$HOME/.kontur-env.sh"

if ! "$DOTNET_DIR/dotnet" --list-sdks 2>/dev/null | grep -q '^9\.'; then
  curl -sSL https://dot.net/v1/dotnet-install.sh -o /tmp/dotnet-install.sh
  bash /tmp/dotnet-install.sh --channel 9.0 --install-dir "$DOTNET_DIR"
fi

{
  echo "export DOTNET_ROOT=\"$DOTNET_DIR\""
  echo "export PATH=\"$DOTNET_DIR:\$PATH\""
  echo "export DOTNET_CLI_TELEMETRY_OPTOUT=1"
  echo "export DOTNET_NOLOGO=1"
  # The SDK aborts at start without ICU unless told to run culture-invariant. Decided when the
  # file is sourced, not now: the agent's container need not have what setup's had. The code
  # under test parses with the invariant culture, so invariant mode changes nothing it checks.
  echo "ldconfig -p 2>/dev/null | grep -q libicuuc || export DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1"
} > "$ENV_FILE"

# `export` in this script does not reach the agent's shell; ~/.bashrc does.
grep -q 'kontur-env.sh' "$HOME/.bashrc" 2>/dev/null || echo '[ -f "$HOME/.kontur-env.sh" ] && . "$HOME/.kontur-env.sh"' >> "$HOME/.bashrc"
# shellcheck disable=SC1090
. "$ENV_FILE"

dotnet --version
# Windows-only projects (WPF app, NAudio) compile on Linux with EnableWindowsTargeting; they
# cannot run here. The win-x64 restore lets a self-contained publish be attempted offline too.
dotnet restore Kontur.sln -p:EnableWindowsTargeting=true
dotnet restore src/Kontur.App -r win-x64 -p:EnableWindowsTargeting=true -p:SelfContained=true -p:PublishSingleFile=true
dotnet build Kontur.sln -nologo -v q -p:EnableWindowsTargeting=true
echo "codex-setup: done"
