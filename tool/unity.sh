#!/usr/bin/env bash
# Run the Unity editor headless against unity/.
#   tool/unity.sh test        EditMode + PlayMode tests (build/editmode.xml, build/playmode.xml)
#   tool/unity.sh apk         development APK  -> build/carrom-dev.apk
#   tool/unity.sh aab CODE    signed release AAB -> build/carrom.aab (needs CARROM_KEYSTORE…)
#   tool/unity.sh capture     render the game to build/screens/*.png (PlayMode Capture tests)
#   tool/unity.sh open        open the project in the editor
# Needs a Unity licence: sign in to Unity Hub once (Personal is free).
set -euo pipefail
cd "$(dirname "$0")/.."
VERSION="$(grep m_EditorVersion: unity/ProjectSettings/ProjectVersion.txt 2>/dev/null | awk '{print $2}')"
VERSION="${VERSION:-6000.3.25f1}"
UNITY="${UNITY:-/Applications/Unity/Hub/Editor/$VERSION/Unity.app/Contents/MacOS/Unity}"
mkdir -p build
case "${1:-}" in
  test)
    "$UNITY" -batchmode -nographics -projectPath unity -runTests -testPlatform EditMode \
      -testResults "$PWD/build/editmode.xml" -logFile build/unity-test.log
    "$UNITY" -batchmode -projectPath unity -runTests -testPlatform PlayMode \
      -testResults "$PWD/build/playmode.xml" -logFile build/unity-playtest.log
    ;;
  apk)
    "$UNITY" -batchmode -nographics -quit -projectPath unity \
      -executeMethod Carrom.Editor.BuildScript.AndroidDev -output "$PWD/build/carrom-dev.apk" -logFile build/unity-apk.log
    ls -lh build/carrom-dev.apk
    ;;
  aab)
    : "${2:?usage: tool/unity.sh aab VERSION_CODE [VERSION_NAME]}"
    "$UNITY" -batchmode -nographics -quit -projectPath unity \
      -executeMethod Carrom.Editor.BuildScript.AndroidRelease -versionCode "$2" -versionName "${3:-0.1.0}" \
      -output "$PWD/build/carrom.aab" -logFile build/unity-aab.log
    ls -lh build/carrom.aab
    echo "Next: tool/crashlytics_upload.sh sends this build's R8 mapping and native symbols to Crashlytics"
    ;;
  capture)
    rm -rf build/screens
    "$UNITY" -batchmode -projectPath unity -runTests -testPlatform PlayMode -testCategory Capture \
      -testResults "$PWD/build/capture.xml" -logFile build/unity-capture.log || true
    grep -o 'result="[A-Za-z]*"' build/capture.xml | head -1
    ls -1 build/screens 2>/dev/null
    ;;
  open)
    "$UNITY" -projectPath unity &
    ;;
  *)
    sed -n '2,8p' "$0"; exit 2 ;;
esac
