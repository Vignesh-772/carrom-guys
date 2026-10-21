#!/usr/bin/env bash
# Everything that can be verified without a Unity licence, in one command:
# the Rust core (and its corpus), the C# twin against that corpus, the
# telemetry rules, and a compile of every Unity runtime script against the
# editor's engine DLLs, as the editor and as Android and iOS players see them.
set -euo pipefail
cd "$(dirname "$0")/.."
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
DOTNET="${DOTNET:-$(command -v dotnet || echo "$HOME/.dotnet/dotnet")}"

echo "== core-rs: fmt, clippy, tests (incl. conformance corpus)"
(cd core-rs && cargo fmt --check && cargo clippy -q --all-targets -- -D warnings && cargo test -q)

echo "== Carrom.Core (C#): corpus replay, wire goldens, AI"
"$DOTNET" test dotnet/Carrom.Core.Tests -c Release -v q --nologo

echo "== Telemetry (C#): Firebase's limits, consent, one report per failure, scrubbing"
"$DOTNET" test dotnet/Carrom.Telemetry.Tests -c Release -v q --nologo

echo "== Unity runtime and editor scripts compile against the engine"
"$DOTNET" build dotnet/Carrom.UnityEditorCompile -v q --nologo

# The JNI and native halves (#if UNITY_ANDROID && !UNITY_EDITOR, UNITY_IOS) are
# otherwise compiled only by a real player build.
echo "== ... and as an Android and an iOS player compile them"
for platform in android ios; do
    "$DOTNET" build dotnet/Carrom.UnityCompile -v q --nologo -p:DefineConstants="UNITY_$(echo $platform | tr a-z A-Z)" \
        -p:IntermediateOutputPath="obj/$platform/" -o "dotnet/Carrom.UnityCompile/bin/$platform"
done

echo "All checks passed."
