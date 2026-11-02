#!/usr/bin/env bash
# Everything that can be verified without a Unity licence, in one command:
# the Rust core (and its corpus), the frozen rules-1 core the server keeps for
# older apps, the C# twin against the corpus, the game's engine-free rules,
# the telemetry rules, the account rules' EditMode tests over Unity
# stand-ins, a compile of every Unity runtime script against the editor's
# engine DLLs (as the editor, an Android player and the iOS target see
# them), the iOS native plugins (CarromNative.mm, CallAudio.mm, and CarromAds.mm
# and CarromFirebase.mm each with and without its SDK's real headers, fetched
# by tool/ios_ads_sdk.sh and tool/ios_firebase_sdk.sh), and the iPhone's
# rewarded-ads and Firebase tests, the Xcode project edits included.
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
GMA_FRAMEWORK=""
FIREBASE_MANIFESTS=""
if xcrun --sdk iphoneos --show-sdk-path >/dev/null 2>&1; then
  echo "== the iOS native plugins compile against the iOS SDK"
  mkdir -p build
  # -fno-objc-exceptions: Unity's Xcode project sets GCC_ENABLE_OBJC_EXCEPTIONS = NO, where
  # @try and @synchronized do not compile (CarromAds.mm once passed here and failed there).
  IOS_CXX=(xcrun -sdk iphoneos clang++ -x objective-c++ -fobjc-arc -fno-objc-exceptions -arch arm64 -miphoneos-version-min=16.0 -Wall -Wextra -Werror)
  "${IOS_CXX[@]}" -c unity/Assets/Plugins/iOS/CarromNative.mm -o build/CarromNative.o
  "${IOS_CXX[@]}" -c unity/Assets/Plugins/iOS/CallAudio.mm -o build/CallAudio.o
  # As an export with no AdMob app id builds it: no ads SDK, and nothing of tracking.
  "${IOS_CXX[@]}" -c unity/Assets/Plugins/iOS/CarromAds.mm -o build/CarromAds-without-sdk.o
  if nm -u build/CarromAds-without-sdk.o | grep -q -E 'GAD|UMP|ATTracking'; then
    echo "CarromAds.mm without the ads SDK still references it (or App Tracking Transparency)"; exit 1
  fi
  echo "== ... and CarromAds.mm against the pinned Google Mobile Ads and UMP headers (IosBuild.AdsPackages)"
  SDK_RC=0
  SDK_SLICES="$(tool/ios_ads_sdk.sh "${CARROM_IOS_ADS_SDK_DIR:-build/ios-ads-sdk}")" || SDK_RC=$?
  if [[ $SDK_RC -eq 0 ]]; then
    GMA_SLICE="$(sed -n 1p <<<"$SDK_SLICES")"
    UMP_SLICE="$(sed -n 2p <<<"$SDK_SLICES")"
    # CARROM_ADS_SDK=1 as IosBuild defines it for UnityFramework with the packages (IosBuild.AdsDefine).
    "${IOS_CXX[@]}" -DCARROM_ADS_SDK=1 -F "$GMA_SLICE" -F "$UMP_SLICE" -c unity/Assets/Plugins/iOS/CarromAds.mm -o build/CarromAds.o
    nm -u build/CarromAds.o | grep -q 'GADRewardedAd' || { echo "CarromAds.mm compiled without the ads SDK's code"; exit 1; }
    # Absolute: dotnet test runs the tests from their bin folder, where a relative path finds
    # nothing and the manifest test quietly skips itself.
    GMA_FRAMEWORK="$(cd "$GMA_SLICE" && pwd)/GoogleMobileAds.framework"
  elif [[ $SDK_RC -eq 2 ]]; then
    echo "   (not checked: the ads SDK could not be downloaded; run again online)"
  else
    exit 1
  fi
  # As an export without Firebase's packages would build it: stubs, nothing of Firebase referenced.
  "${IOS_CXX[@]}" -c unity/Assets/Plugins/iOS/CarromFirebase.mm -o build/CarromFirebase-without-sdk.o
  if nm -u build/CarromFirebase-without-sdk.o | grep -q -E '_FIR[A-Z]'; then
    echo "CarromFirebase.mm without the Firebase SDK still references it"; exit 1
  fi
  echo "== ... and CarromFirebase.mm against the pinned Firebase headers (IosBuild.FirebaseVersion)"
  FB_RC=0
  FB_PATHS="$(tool/ios_firebase_sdk.sh "${CARROM_IOS_FIREBASE_SDK_DIR:-build/ios-firebase-sdk}")" || FB_RC=$?
  if [[ $FB_RC -eq 0 ]]; then
    # CARROM_FIREBASE_SDK=1 as IosBuild defines it for UnityFramework with the packages (IosBuild.FirebaseDefine).
    "${IOS_CXX[@]}" -DCARROM_FIREBASE_SDK=1 -F "$(sed -n 1p <<<"$FB_PATHS")" -I "$(sed -n 2p <<<"$FB_PATHS")" \
      -c unity/Assets/Plugins/iOS/CarromFirebase.mm -o build/CarromFirebase.o
    nm -u build/CarromFirebase.o | grep -q 'OBJC_CLASS_$_FIRCrashlytics' || { echo "CarromFirebase.mm compiled without Firebase's code"; exit 1; }
    FIREBASE_MANIFESTS="$(cd "$(sed -n 3p <<<"$FB_PATHS")" && pwd)"
  elif [[ $FB_RC -eq 2 ]]; then
    echo "   (not checked: the Firebase SDK could not be downloaded; run again online)"
  else
    exit 1
  fi
fi

# The iPhone's rewarded ads and Firebase without Unity: the tracking decision, the plugins'
# order of calls and text, Info.plist, the privacy manifest (held to the fetched SDKs' own)
# and the Swift packages written into the iOS module's own trampoline project.
if [[ -d "$UNITY_IOS_MODULE" ]]; then
  echo "== iPhone rewarded ads and Firebase: tracking, the plugins, Info.plist, privacy manifest, Swift packages"
  CARROM_GMA_FRAMEWORK="$GMA_FRAMEWORK" CARROM_FIREBASE_MANIFESTS="$FIREBASE_MANIFESTS" "$DOTNET" test dotnet/Carrom.IosAds.Tests -c Release -v q --nologo
fi

echo "All checks passed."
