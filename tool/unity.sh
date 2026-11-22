#!/usr/bin/env bash
# Run the Unity editor headless against unity/.
#   tool/unity.sh test        EditMode + PlayMode tests (build/editmode.xml, build/playmode.xml)
#   tool/unity.sh apk         development APK  -> build/carrom-dev.apk
#   tool/unity.sh aab CODE    signed release AAB -> build/carrom.aab (needs CARROM_KEYSTORE…; CARROM_ADMOB_APP_ID= builds it without ads)
#   tool/unity.sh capture     render the game to build/screens/*.png (PlayMode Capture tests)
#   tool/unity.sh capture-ios the interface as App Store screenshots -> build/screens-ios (1206x2622, iPhone rules)
#   tool/unity.sh open        open the project in the editor
#   tool/unity.sh ios BUILD [VERSION]  App Store Xcode project -> build/ios (needs CARROM_APPLE_TEAM_ID)
#   tool/unity.sh ios-dev [sim]        development Xcode project -> build/ios-dev (sim: for the Simulator)
#   tool/unity.sh ios-upload           archive build/ios, sign it and upload it to App Store Connect (Xcode 26)
# Needs a Unity licence: sign in to Unity Hub once (Personal is free). iOS needs
# Unity's iOS Build Support and Xcode; docs/ios-release.md has the whole path.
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
  capture-ios)
    # The interface at the iPhone size App Store Connect takes (1206x2622, its "medium
    # display" slot) under the iPhone's rules: the store screenshots, in build/screens-ios.
    rm -rf build/screens-ios
    CARROM_CAPTURE_IPHONE=1 "$UNITY" -batchmode -projectPath unity -runTests -testPlatform PlayMode \
      -testFilter Carrom.Play.Tests.CaptureInterface \
      -testResults "$PWD/build/capture-ios.xml" -logFile build/unity-capture-ios.log || true
    grep -o 'result="[A-Za-z]*"' build/capture-ios.xml | head -1
    ls -1 build/screens-ios 2>/dev/null
    ;;
  open)
    "$UNITY" -projectPath unity &
    ;;
  ios)
    : "${2:?usage: tool/unity.sh ios BUILD_NUMBER [VERSION_NAME]}"
    : "${CARROM_APPLE_TEAM_ID:?set CARROM_APPLE_TEAM_ID (developer.apple.com, Membership details)}"
    # -buildTarget iOS: the Xcode post-process (Editor/IosBuild.cs) compiles only for that target.
    "$UNITY" -batchmode -nographics -quit -buildTarget iOS -projectPath unity \
      -executeMethod Carrom.Editor.BuildScript.IOSRelease -buildNumber "$2" -versionName "${3:-0.1.0}" \
      -output "$PWD/build/ios" -logFile build/unity-ios.log
    ls -d build/ios/Unity-iPhone.xcodeproj
    ;;
  ios-dev)
    SDK=()
    [[ "${2:-}" == sim ]] && SDK=(-iosSdk simulator)
    "$UNITY" -batchmode -nographics -quit -buildTarget iOS -projectPath unity \
      -executeMethod Carrom.Editor.BuildScript.IOSDev ${SDK[@]+"${SDK[@]}"} \
      -output "$PWD/build/ios-dev" -logFile build/unity-ios-dev.log
    ls -d build/ios-dev/Unity-iPhone.xcodeproj
    ;;
  ios-upload)
    : "${CARROM_APPLE_TEAM_ID:?set CARROM_APPLE_TEAM_ID}"
    [[ -d build/ios/Unity-iPhone.xcodeproj ]] || { echo "export the project first: tool/unity.sh ios BUILD"; exit 1; }
    # An App Store Connect API key (ASC_KEY_PATH, ASC_KEY_ID, ASC_ISSUER_ID) signs in without
    # a person; without one, xcodebuild uses the Apple ID signed in to Xcode (Settings, Accounts).
    AUTH=()
    if [[ -n "${ASC_KEY_PATH:-}" ]]; then
      AUTH=(-authenticationKeyPath "$ASC_KEY_PATH" -authenticationKeyID "${ASC_KEY_ID:?}" -authenticationKeyIssuerID "${ASC_ISSUER_ID:?}")
    fi
    rm -rf build/carrom.xcarchive build/ios-export
    # The Swift packages in a known place: Crashlytics' upload-symbols comes with them
    # (tool/crashlytics_upload.sh ios, after this).
    xcodebuild -project build/ios/Unity-iPhone.xcodeproj -scheme Unity-iPhone -configuration Release \
      -destination 'generic/platform=iOS' -archivePath build/carrom.xcarchive \
      -clonedSourcePackagesDirPath build/ios-packages \
      -allowProvisioningUpdates ${AUTH[@]+"${AUTH[@]}"} DEVELOPMENT_TEAM="$CARROM_APPLE_TEAM_ID" archive
    cp tool/ios-export.plist build/ios-export.plist
    plutil -replace teamID -string "$CARROM_APPLE_TEAM_ID" build/ios-export.plist
    # destination=upload in the options: this sends the signed build to App Store Connect.
    xcodebuild -exportArchive -archivePath build/carrom.xcarchive -exportOptionsPlist build/ios-export.plist \
      -exportPath build/ios-export -allowProvisioningUpdates ${AUTH[@]+"${AUTH[@]}"}
    ;;
  *)
    sed -n '2,12p' "$0"; exit 2 ;;
esac
