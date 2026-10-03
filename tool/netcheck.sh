#!/usr/bin/env bash
# Live check of the Unity client's online layer against a running server
# (default http://localhost:8080; override with NETCHECK_HOST). Start the
# server first, from the ChessMate worktree:
#   ADS_SSV_MODE=insecure-dev cargo run -p server
# Pass "offline" to run only the session-logic checks (no server needed).
# The progression checks play fresh guests through every progression
# endpoint. Set NETCHECK_SPARRING to the server's sparring bot binary
# (cargo build -p server --example carrom_sparring, in that worktree:
# target/debug/examples/carrom_sparring) to add a quick match against it.
set -euo pipefail
cd "$(dirname "$0")/.."
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
DOTNET="${DOTNET:-$(command -v dotnet || echo "$HOME/.dotnet/dotnet")}"
exec "$DOTNET" run --project dotnet/Carrom.NetCheck -- "$@"
