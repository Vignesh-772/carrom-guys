#!/usr/bin/env bash
# Everything that can be verified without a Unity licence, in one command:
# the Rust core (and its corpus), the frozen rules-1 core the server keeps for
# older apps, the C# twin against the corpus, the game's engine-free rules,
# the telemetry rules, the account rules' EditMode tests over Unity
# stand-ins, a compile of every Unity runtime script against the editor's
# engine DLLs (as the editor, an Android player and the iOS target see
# them), and the iOS native plugins.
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

echo "== Carrom.Game's engine-free rules: the striker's gesture, the aim guide, the turn clock, how a bracket reads"
"$DOTNET" test dotnet/Carrom.Game.Tests -c Release -v q --nologo

echo "== Telemetry (C#): Firebase's limits, consent, one report per failure, scrubbing"
"$DOTNET" test dotnet/Carrom.Telemetry.Tests -c Release -v q --nologo

echo "== the account rules: Play Games, Sign in with Apple, link codes, deletion (EditMode tests over Unity stand-ins)"
"$DOTNET" test dotnet/Carrom.Account.Tests -c Release -v q --nologo

echo "== Unity runtime and editor scripts compile against the engine"
"$DOTNET" build dotnet/Carrom.UnityEditorCompile -v q --nologo

# The JNI half (#if UNITY_ANDROID && !UNITY_EDITOR) is otherwise compiled only
# by a real player build. The iOS half has its own projects, just below.
echo "== ... and as an Android player compiles them"
"$DOTNET" build dotnet/Carrom.UnityCompile -v q --nologo -p:DefineConstants=UNITY_ANDROID \
    -p:IntermediateOutputPath="obj/android/" -o "dotnet/Carrom.UnityCompile/bin/android"

# The same scripts as an iPhone build sees them (UNITY_IOS), so the iOS-only
# branches compile too, and the Xcode post-process against the iOS module.
UNITY_IOS_MODULE="/Applications/Unity/Hub/Editor/6000.3.25f1/PlaybackEngines/iOSSupport"
if [[ -d "$UNITY_IOS_MODULE" ]]; then
  echo "== Unity scripts and the Xcode post-process as the iOS target compiles them"
  "$DOTNET" build dotnet/Carrom.UnityEditorCompile.iOS -v q --nologo
else
  echo "== Unity scripts as the iOS target compiles them (no iOS Build Support: Xcode post-process unchecked)"
  "$DOTNET" build dotnet/Carrom.UnityCompile.iOS -v q --nologo
fi
if xcrun --sdk iphoneos --show-sdk-path >/dev/null 2>&1; then
  echo "== the iOS native plugins compile against the iOS SDK, as Unity's Xcode project builds them"
  mkdir -p build
  # No Objective-C exceptions there: a @try that builds here would fail the archive.
  for plugin in unity/Assets/Plugins/iOS/*.mm; do
    xcrun -sdk iphoneos clang++ -x objective-c++ -fobjc-arc -fno-objc-exceptions -arch arm64 -miphoneos-version-min=16.0 \
      -Wall -Wextra -Werror -c "$plugin" -o "build/$(basename "$plugin" .mm).o"
  done
fi

echo "All checks passed."
