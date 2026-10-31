#!/usr/bin/env bash
# Fetches the Google Mobile Ads and UMP SDKs for iOS at the exact versions
# Editor/IosBuild.cs pins (IosBuild.AdsPackages) into DIR (default
# build/ios-ads-sdk, which git ignores), the way Xcode's Swift Package Manager
# does: each package's Package.swift at that tag names a zip and its SHA-256,
# and a zip that does not match is refused. Prints the two device slices
# (GoogleMobileAds, then UserMessagingPlatform) for clang's -F, one per line.
#
# tool/check.sh uses it to compile Plugins/iOS/CarromAds.mm against the real
# headers, and to hold the privacy manifest to the SDK's own. Nothing it fetches
# is committed; a fetched version is kept and reused.
#
# Exit 2: the SDK could not be downloaded (offline). Exit 1: anything else,
# a checksum that does not match included.
#
#   tool/ios_ads_sdk.sh [DIR]
set -euo pipefail
cd "$(dirname "$0")/.."
DIR="${1:-build/ios-ads-sdk}"
SPEC=unity/Assets/Carrom/Editor/IosBuild.cs

# The exact version IosBuild pins for a googleads repository.
version_of() {
  sed -n "s#.*github\.com/googleads/$1\.git\", \"\([0-9][0-9.]*\)\".*#\1#p" "$SPEC" | head -1
}

# fetch REPOSITORY FRAMEWORK: the framework's device slice, fetched if not there yet.
fetch() {
  local repo="$1" name="$2" version out
  version="$(version_of "$repo")"
  [[ -n "$version" ]] || { echo "ios_ads_sdk: no version for $repo in $SPEC (IosBuild.AdsPackages)" >&2; exit 1; }
  out="$DIR/$name-$version"
  if [[ ! -d "$out/$name.xcframework/ios-arm64" ]]; then
    mkdir -p "$DIR"
    local manifest flat url sum zip
    manifest="$(curl -fsSL "https://raw.githubusercontent.com/googleads/$repo/$version/Package.swift")" \
      || { echo "ios_ads_sdk: could not fetch $repo's Package.swift at $version" >&2; exit 2; }
    flat="$(printf '%s' "$manifest" | tr -d ' \n\t')"
    url="$(printf '%s' "$flat" | sed -n 's#.*url:"\(https://[^"]*\.zip\)",checksum:"\([0-9a-f]\{64\}\)".*#\1#p')"
    sum="$(printf '%s' "$flat" | sed -n 's#.*url:"\(https://[^"]*\.zip\)",checksum:"\([0-9a-f]\{64\}\)".*#\2#p')"
    [[ -n "$url" && -n "$sum" ]] || { echo "ios_ads_sdk: $repo $version's Package.swift names no binary zip and checksum" >&2; exit 1; }
    zip="$DIR/$name-$version.zip"
    curl -fsSL -o "$zip" "$url" || { rm -f "$zip"; echo "ios_ads_sdk: could not download $url" >&2; exit 2; }
    if ! echo "$sum  $zip" | shasum -a 256 -c - >/dev/null 2>&1; then
      rm -f "$zip"
      echo "ios_ads_sdk: $url does not match the checksum its Package.swift gives ($sum)" >&2
      exit 1
    fi
    rm -rf "$out"
    mkdir -p "$out"
    unzip -q "$zip" -d "$out"
    rm -f "$zip"
    [[ -d "$out/$name.xcframework/ios-arm64" ]] || { echo "ios_ads_sdk: $name.xcframework has no ios-arm64 slice" >&2; exit 1; }
  fi
  echo "$out/$name.xcframework/ios-arm64"
}

fetch swift-package-manager-google-mobile-ads GoogleMobileAds
fetch swift-package-manager-google-user-messaging-platform UserMessagingPlatform
