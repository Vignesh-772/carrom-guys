#!/usr/bin/env bash
# Sends a release's R8 mapping and native symbol tables to Crashlytics, so its
# Java and IL2CPP stacks read as code. This is the Crashlytics Gradle plugin's
# job, which this build does without (Telemetry.androidlib/build.gradle says
# why); the firebase CLI does it from the bundle instead.
#
#   tool/unity.sh aab CODE NAME          # writes build/carrom.aab and build/crashlytics-build-id.xml
#   tool/crashlytics_upload.sh [AAB]     # default build/carrom.aab
#
#   tool/unity.sh ios-upload             # writes build/carrom.xcarchive, packages in build/ios-packages
#   tool/crashlytics_upload.sh ios [ARCHIVE]
#
# The iPhone needs no firebase CLI: Crashlytics' own upload-symbols, from the
# Swift package the archive was built with, sends the archive's dSYMs
# (UnityFramework's carries IL2CPP's code) under the app in
# GoogleService-Info.plist. Run it once per iPhone release, online.
#
# Run it once per release, from a machine whose firebase CLI (npm i -g
# firebase-tools) is logged in to the carrom-guys project with Crashlytics
# access. The symbol upload runs Java (17 is fine) and reads ~76 MB for arm64
# libil2cpp alone. DRY_RUN=1 builds the native symbols without sending them.
set -euo pipefail
cd "$(dirname "$0")/.."

if [[ "${1:-}" == ios ]]; then
    ARCHIVE="${2:-build/carrom.xcarchive}"
    UPLOAD=build/ios-packages/checkouts/firebase-ios-sdk/Crashlytics/upload-symbols
    PLIST=unity/Assets/GoogleService-Info.plist
    [ -d "$ARCHIVE/dSYMs" ] || { echo "no dSYMs in $ARCHIVE: run tool/unity.sh ios-upload first"; exit 1; }
    [ -x "$UPLOAD" ] || { echo "no $UPLOAD: tool/unity.sh ios-upload keeps the Swift packages there"; exit 1; }
    ls -1 "$ARCHIVE/dSYMs"
    if [ -n "${DRY_RUN:-}" ]; then echo "(dry run: nothing sent)"; exit 0; fi
    "$UPLOAD" -gsp "$PLIST" -p ios "$ARCHIVE/dSYMs"
    exit 0
fi

AAB="${1:-build/carrom.aab}"
OUT="build/crashlytics"
ID_XML="$(dirname "$AAB")/crashlytics-build-id.xml"
IDS=unity/Assets/Plugins/Android/RemoteConfig.androidlib/res/values/firebase-ids.xml

command -v firebase >/dev/null || { echo "firebase CLI not found (npm i -g firebase-tools)"; exit 1; }
[ -f "$AAB" ] || { echo "no bundle at $AAB: run tool/unity.sh aab first"; exit 1; }
[ -f "$ID_XML" ] || { echo "no $ID_XML: BuildScript.AndroidRelease writes it with the bundle"; exit 1; }
APP="$(sed -n 's/.*name="google_app_id"[^>]*>\([^<]*\)<.*/\1/p' "$IDS")"
[ -n "$APP" ] || { echo "no google_app_id in $IDS"; exit 1; }
ID="$(sed -n 's/.*mapping_file_id"[^>]*>\([^<]*\)<.*/\1/p' "$ID_XML")"

[ -n "$ID" ] || { echo "no mapping_file_id in $ID_XML"; exit 1; }

# The mapping is filed under the id the bundle carries; one that does not match
# the bundle uploads fine and then deobfuscates nothing. grep reads to the end
# (-c, not -q): under pipefail, -q stopping at the first match kills unzip with
# SIGPIPE, and the check would refuse every bundle whose id sits early in the table.
if ! unzip -p "$AAB" base/resources.pb | LC_ALL=C grep -ac -- "$ID" >/dev/null; then
    echo "$AAB does not carry Crashlytics build id $ID (from $ID_XML): build and upload from the same run"
    exit 1
fi

rm -rf "$OUT"
mkdir -p "$OUT/symbols"
# Unity copies R8's mapping next to the bundle; the bundle has its own copy too.
MAPPING="$(dirname "$AAB")/$(basename "$AAB" .aab)_mapping.txt"
if [ ! -f "$MAPPING" ]; then
    MAPPING="$OUT/mapping.txt"
    unzip -p "$AAB" BUNDLE-METADATA/com.android.tools.build.obfuscation/proguard.map > "$MAPPING"
fi
[ -s "$MAPPING" ] || { echo "no R8 mapping in or beside $AAB (is minifyRelease on?)"; exit 1; }

# The CLI only reads files named *.so: the bundle's symbol tables are *.so.sym.
unzip -q "$AAB" 'BUNDLE-METADATA/com.android.tools.build.debugsymbols/*' -d "$OUT/raw"
for sym in "$OUT"/raw/BUNDLE-METADATA/com.android.tools.build.debugsymbols/*/*.so.sym; do
    abi="$(basename "$(dirname "$sym")")"
    mkdir -p "$OUT/symbols/$abi"
    cp "$sym" "$OUT/symbols/$abi/$(basename "$sym" .sym)"
done
ls -R "$OUT/symbols" | head -20

if [ "${DRY_RUN:-0}" = 1 ]; then
    firebase crashlytics:symbols:upload --app="$APP" --dry-run "$OUT/symbols"
    echo "dry run: nothing sent (mapping $MAPPING, build id $ID)"
    exit 0
fi
firebase crashlytics:mappingfile:upload --app="$APP" --resource-file="$ID_XML" "$MAPPING"
firebase crashlytics:symbols:upload --app="$APP" "$OUT/symbols"
echo "Crashlytics has build $ID's mapping and native symbols."
