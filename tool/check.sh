#!/usr/bin/env bash
# Everything that can be verified without a Unity licence, in one command:
# the Rust core (and its corpus), the frozen rules-1 core the server keeps for
# older apps, the C# twin against the corpus, the game's engine-free rules, and
# a compile of every Unity runtime script against the editor's engine DLLs.
set -euo pipefail
cd "$(dirname "$0")/.."
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
DOTNET="${DOTNET:-$(command -v dotnet || echo "$HOME/.dotnet/dotnet")}"

echo "== core-rs: fmt, clippy, tests (incl. conformance corpus)"
(cd core-rs && cargo fmt --check && cargo clippy -q --all-targets -- -D warnings && cargo test -q)

echo "== core-rs-v1 (rules 1, frozen for the server): fmt, clippy, the v1 corpus"
(cd core-rs-v1/core-rs && cargo fmt --check && cargo clippy -q --all-targets -- -D warnings && cargo test -q)

echo "== Carrom.Core (C#): corpus replay, wire goldens, AI"
"$DOTNET" test dotnet/Carrom.Core.Tests -c Release -v q --nologo

echo "== Carrom.Game's engine-free rules: the striker's gesture, the aim guide, the turn clock"
"$DOTNET" test dotnet/Carrom.Game.Tests -c Release -v q --nologo

echo "== Unity runtime and editor scripts compile against the engine"
"$DOTNET" build dotnet/Carrom.UnityEditorCompile -v q --nologo

echo "All checks passed."
