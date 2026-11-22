#!/usr/bin/env bash
# Fetches what tool/check.sh needs of the Firebase iOS SDK at the exact version
# Editor/IosBuild.cs pins (IosBuild.FirebaseVersion) into DIR (default
# build/ios-firebase-sdk, which git ignores): the Analytics framework the way
# Xcode's Swift Package Manager does (Package.swift at that tag names the zip and
# its SHA-256, and a zip that does not match is refused), and, from the same
# tag, the public headers of the source-built SDKs (Core, Crashlytics, Remote
# Config) and the privacy manifests every SDK the app links ships. Prints three
# lines: the Analytics device slice (for clang's -F), the headers (for -I) and
# the manifests' folder.
#
# check.sh compiles Plugins/iOS/CarromFirebase.mm against these headers, and
# holds the app's privacy manifest to the SDKs' own. Nothing it fetches is
# committed; a fetched version is kept and reused.
#
# Exit 2: the SDK could not be downloaded (offline). Exit 1: anything else, a
# checksum that does not match included.
#
#   tool/ios_firebase_sdk.sh [DIR]
set -euo pipefail
cd "$(dirname "$0")/.."
DIR="${1:-build/ios-firebase-sdk}"
SPEC=unity/Assets/Carrom/Editor/IosBuild.cs
REPO=https://raw.githubusercontent.com/firebase/firebase-ios-sdk

VERSION="$(sed -n 's#.*FirebaseVersion = "\([0-9][0-9.]*\)".*#\1#p' "$SPEC" | head -1)"
[[ -n "$VERSION" ]] || { echo "ios_firebase_sdk: no FirebaseVersion in $SPEC" >&2; exit 1; }
OUT="$DIR/firebase-$VERSION"

# The public headers of each source-built SDK the plugin imports, by the path its
# Package.swift target gives (publicHeadersPath) at this version. A header a later
# version adds to an umbrella fails the compile, which is the place to add it here.
HEADERS=(
  "FirebaseCore/Sources/Public/FirebaseCore:FIRApp.h FIRConfiguration.h FIRLoggerLevel.h FIROptions.h FIRTimestamp.h FIRVersion.h FirebaseCore.h"
  "Crashlytics/Crashlytics/Public/FirebaseCrashlytics:FIRCrashlytics.h FIRCrashlyticsReport.h FIRExceptionModel.h FIRStackFrame.h FirebaseCrashlytics.h"
  "FirebaseRemoteConfig/Sources/Public/FirebaseRemoteConfig:FIRRemoteConfig.h FirebaseRemoteConfig.h"
)

# The privacy manifests of the source-built SDKs the products link (FirebaseCore,
# FirebaseAnalyticsCore, FirebaseCrashlytics, FirebaseRemoteConfig and what they
# depend on in this repository). The Analytics binaries ship none: Google's
# disclosure page says so, and IosBuild.TelemetryCollectedData states theirs.
MANIFESTS=(
  Crashlytics/Resources
  FirebaseABTesting/Sources/Resources
  FirebaseCore/Extension/Resources
  FirebaseCore/Internal/Sources/Resources
  FirebaseCore/Sources/Resources
  FirebaseInstallations/Source/Library/Resources
  FirebaseRemoteConfig/Swift/Resources
)

get() { curl -fsSL --max-time 60 --retry 2 "$@"; }

if [[ ! -f "$OUT/.complete" ]]; then
  rm -rf "$OUT"
  mkdir -p "$OUT/include" "$OUT/manifests"
  manifest="$(get "$REPO/$VERSION/Package.swift")" \
    || { echo "ios_firebase_sdk: could not fetch firebase-ios-sdk's Package.swift at $VERSION" >&2; exit 2; }
  flat="$(printf '%s' "$manifest" | tr -d ' \n\t')"
  url="$(printf '%s' "$flat" | sed -n 's#.*name:"FirebaseAnalytics",url:"\(https://[^"]*\.zip\)",checksum:"\([0-9a-f]\{64\}\)".*#\1#p')"
  sum="$(printf '%s' "$flat" | sed -n 's#.*name:"FirebaseAnalytics",url:"\(https://[^"]*\.zip\)",checksum:"\([0-9a-f]\{64\}\)".*#\2#p')"
  [[ -n "$url" && -n "$sum" ]] || { echo "ios_firebase_sdk: $VERSION's Package.swift names no FirebaseAnalytics zip and checksum" >&2; exit 1; }
  zip="$OUT/FirebaseAnalytics.zip"
  get -o "$zip" "$url" || { rm -f "$zip"; echo "ios_firebase_sdk: could not download $url" >&2; exit 2; }
  if ! echo "$sum  $zip" | shasum -a 256 -c - >/dev/null 2>&1; then
    rm -rf "$OUT"
    echo "ios_firebase_sdk: $url does not match the checksum its Package.swift gives ($sum)" >&2
    exit 1
  fi
  unzip -q "$zip" -d "$OUT"
  rm -f "$zip"
  [[ -d "$OUT/FirebaseAnalytics.xcframework/ios-arm64" ]] || { echo "ios_firebase_sdk: FirebaseAnalytics.xcframework has no ios-arm64 slice" >&2; exit 1; }
  for entry in "${HEADERS[@]}"; do
    path="${entry%%:*}"
    module="$(basename "$path")"
    mkdir -p "$OUT/include/$module"
    for header in ${entry#*:}; do
      get -o "$OUT/include/$module/$header" "$REPO/$VERSION/$path/$header" \
        || { echo "ios_firebase_sdk: could not fetch $path/$header at $VERSION" >&2; exit 2; }
    done
  done
  for path in "${MANIFESTS[@]}"; do
    name="$(echo "$path" | cut -d/ -f1-2 | tr / _)"
    get -o "$OUT/manifests/$name.xcprivacy" "$REPO/$VERSION/$path/PrivacyInfo.xcprivacy" \
      || { echo "ios_firebase_sdk: could not fetch $path/PrivacyInfo.xcprivacy at $VERSION" >&2; exit 2; }
  done
  touch "$OUT/.complete"
fi
echo "$OUT/FirebaseAnalytics.xcframework/ios-arm64"
echo "$OUT/include"
echo "$OUT/manifests"
