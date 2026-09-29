#!/usr/bin/env bash
# Live check of the Unity client's online layer against a running server
# (default http://localhost:8080; override with NETCHECK_HOST). Start the
# server first, from the ChessMate worktree:
#   ADS_SSV_MODE=insecure-dev cargo run -p server
# Pass "offline" to run only the session-logic checks (no server needed).
set -euo pipefail
cd "$(dirname "$0")/.."
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
DOTNET="${DOTNET:-$(command -v dotnet || echo "$HOME/.dotnet/dotnet")}"
exec "$DOTNET" run --project dotnet/Carrom.NetCheck -- "$@"
