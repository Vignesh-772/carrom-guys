# iOS release (App Store)

The first App Store build of Carrom Guys, and every one after it. The code side
is done on `feat/ios-ready`; what is left is the owner's: an Apple account,
the toolchain on the build Mac, App Store Connect, and a test on a real iPhone.

## What the iPhone build is

Owner's decisions of October 2026, enforced in code (`Services/PlatformRules.cs`,
`Editor/IosBuild.cs`, `Editor/BuildScript.cs`):

- **iPhone only.** No iPad build, so no iPad screenshots and no iPad review.
  Portrait, full screen, iOS 16.0 or later (LiveKit's library needs 16), arm64, Metal.
- **Accounts.** A new player starts as a guest of the phone. **Sign in with
  Apple** (Account, the profile, and a new install's "Played before?") brings
  the account back after a reinstall or on a new iPhone, and **link codes**
  carry it to and from an Android phone (`docs/adr/0008-account-linking.md`,
  `docs/api.md` Accounts). Both appear only when the server lists them
  (`auth_providers` in `/app-config`); against an older server the iPhone is
  guest-only, as before. No third-party sign-in exists on iOS, so guideline 4.8
  asks nothing more. Account and Help text never mention Play Games, Google or
  Android. Deleting the account works from Account > Delete (guideline
  5.1.1(v)), and the server revokes Apple's tokens when it has the Apple key
  (below).
- **No money.** No coin packs (they need Apple's in-app purchase, which the
  server cannot verify yet) and no ad offers (no ad SDK on iOS). The shop sells
  skins and room cards for coins earned in play, which guideline 3.1.1 allows.
- **No analytics, ads or Firebase on iOS.** Remote Config does not reach the
  iPhone app (it plays by the compiled defaults), and any telemetry stays a
  null sink there until Firebase's iOS SDK is in.
- **Room voice ships**, with the microphone purpose string, the `-ObjC` flag and
  frameworks LiveKit needs, a permission check that handles a refusal, and the
  game's sound put back after a call or a trip to the background. Remote off
  switches: the server's `voice` flag (both platforms) and `voice_ios` in the
  client Remote Config template (iOS only, once the iOS app fetches Remote Config).
- **No "Coming soon".** Quick match, Tournament rooms, the Language row and the
  "on their way" teasers are not shown on iOS (guideline 2.1). Online is
  "Rooms with friends".
- **Report and block** (guideline 1.2): a room member's card (the ⋮ on their
  portrait) and any friend's or requester's face on the Friends page open
  Report and Block. Reports go to the admin dashboard's support reports
  (category `player`). Blocking is kept on the phone: the player is not heard,
  their name shows as "Blocked player", their requests are hidden, and they are
  unfriended, which stops their room invites.
- **The build number is real.** CFBundleVersion is the whole number passed to
  `tool/unity.sh ios BUILD`, and the app sends it as `build`, so the server's
  `min_supported_build.ios` can force an update. Use the same rising counter as
  Android's version code (never reuse a number).

## Owner checklist

### On the build Mac
1. **Disk space.** About 10 GB is free; plan on 45 GB. Xcode 26 and its iOS
   platform take about 20 GB, the first Unity import of the project (there is
   no `unity/Library` yet) 5–10 GB, and an IL2CPP Xcode project with its
   DerivedData another 10 GB. Old `build/*.aab` and `*.apks` free about 2 GB;
   `xcrun simctl delete unavailable` and `~/Library/Developer/Xcode/DerivedData`
   free more.
2. **Xcode 26 or later.** Since 28 April 2026 App Store Connect accepts only
   builds made with Xcode 26 and the iOS 26 SDK. Xcode 16.4 (installed) can
   build for the Simulator and a device, but its uploads are refused. Check the
   release notes' minimum macOS against this Mac (15.6.1), then
   `sudo xcode-select -s /Applications/Xcode.app` and open Xcode once to install
   the iOS platform.
3. **Unity iOS Build Support** for 6000.3.25f1: installed.

### At Apple
4. **Apple Developer Program** membership (99 USD a year). Note the **Team ID**
   (developer.apple.com > Membership details): it is `CARROM_APPLE_TEAM_ID`.
5. **Bundle ID** `in.vickyapp.carromguys` (Certificates, IDs & Profiles >
   Identifiers). Automatic signing registers it if it is missing. Its one
   capability is **Sign in with Apple**, from the app's entitlement (ADR 0008).
   Automatic signing normally ticks it; check it under the identifier. There is
   no push, Game Center or in-app purchase yet.
   For Sign in with Apple the server needs:
   - `CARROM_APPLE_AUDIENCES=in.vickyapp.carromguys`. Setting it turns Apple
     sign-in on.
   - A **key**, because Apple requires its tokens to be revoked when an account
     is deleted. Create it under Keys > +, with Sign in with Apple enabled and
     this App ID as its primary. Download the `.p8`; it can be downloaded only
     once. Then set `CARROM_APPLE_TEAM_ID`, `CARROM_APPLE_KEY_ID` and
     `CARROM_APPLE_PRIVATE_KEY` (the `.p8`'s contents). Never commit the key.
6. **App Store Connect record**: New App, iOS, name "Carrom Guys" (if it is
   taken, pick the store name; the home-screen name stays "Carrom Guys"),
   primary language English, bundle ID above, SKU `carromguys`. Category Games
   (Board), free, and choose the countries.
7. **Signing.** Automatic signing for the team. Either sign in to Xcode with an
   Apple ID of the team (Xcode > Settings > Accounts), or create an App Store
   Connect API key (Users and Access > Integrations, role App Manager) and set
   `ASC_KEY_PATH` (the `.p8`), `ASC_KEY_ID` and `ASC_ISSUER_ID`. Never commit
   the key (`*.p8` is git-ignored).
8. **Screenshots.** iPhone 6.9-inch, portrait, 1320 × 2868 (or 1290 × 2796);
   App Store Connect accepts 6.5-inch (1284 × 2778 or 1242 × 2688) instead.
   `store/screens/` holds 1080 × 1920 Android shots, which it refuses. Take them
   from the Simulator (iPhone 17 Pro Max or 16 Pro Max, `xcrun simctl io booted
   screenshot shot.png`) or a device. Three to ten: home, a match in play, a
   friends' room, the Journey map, the shop.
9. **App Privacy** (App Store Connect > App Privacy). It must match the privacy
   manifest the build carries (`IosBuild.CollectedData`). Tracking: **No**.
   Data collected, all **linked to the user**, **not used for tracking**,
   purpose **App Functionality**:
   - Identifiers: User ID (the account); Device ID (a hash of the vendor ID,
     sent at sign-in so the welcome reward is paid once per phone).
   - User Content: Gameplay Content (matches, progress, rooms); Other User
     Content (display name, avatar); Customer Support (Report a problem,
     Report player).
   - Diagnostics: Other Diagnostic Data (the recent log a report may carry).
   - Other Data: the age bracket from the age gate.

   Not collected: audio (room voice is relayed live and never stored), usage
   data and advertising data (no analytics or ads on iOS), location, contacts,
   contact info, purchases (coins are earned in play, not bought). If iOS
   gains telemetry or ads, update the label and `IosBuild.CollectedData` together.

   Sign in with Apple adds nothing to this list: the app asks Apple for no
   scopes, so neither the name nor the email is ever requested, and the Apple
   ID's identifier the server keeps is the account's User ID, already declared.
10. **Privacy policy and support URLs.** The site's privacy policy and terms
    name only Google Play and Android, and `room.html` says to open the link on
    an Android phone. Before submitting, add the App Store, the microphone (room
    voice) and "no ads or analytics on iOS" to the policy, and give a support
    URL (the site's contact page or a mail link).
11. **Export compliance.** The build says `ITSAppUsesNonExemptEncryption = NO`:
    it uses only the encryption built into iOS (HTTPS, WSS) and WebRTC's
    standard DTLS-SRTP for voice, which is exempt. Confirm that answer once; to
    change it, edit `IosBuild.UsesNonExemptEncryption`.
12. **Age rating.** Answer the questionnaire with user-generated content
    (display names) and voice chat with other players (in friends' rooms only;
    never for accounts under 13, which the server refuses), and no gambling:
    stake tables stay off and coins are never wagered.
13. **EU.** If the app is offered in the EU, declare trader status (Digital
    Services Act) in App Store Connect, or leave the EU out.
14. **Review notes** (App Review Information), for example:

    > No sign-in is needed: the game makes a guest account on first online use
    > (it asks the player's age once). Home > VS COMPUTER plays a full match
    > offline. Home > TRAINING is the Journey of trick-shot stages. Online >
    > Create room opens a friends' room with a code; a second device joins with
    > Join room and the code. In a room, the ⋮ on another player's portrait
    > opens Report and Block; on Friends, tapping a face does the same. Voice
    > chat in rooms asks for the microphone when the room opens and stays off
    > until the player taps the mic. Account > Delete deletes the account.

    Attach a short screen recording of a two-phone room if you can.

## Build and upload

```sh
export CARROM_APPLE_TEAM_ID=ABCDE12345     # the team's ID
tool/unity.sh ios 13 0.4.0                 # BUILD (CFBundleVersion) and VERSION -> build/ios
tool/unity.sh ios-upload                   # archive, sign and upload (needs Xcode 26)
```

`ios` exports the Xcode project (log: `build/unity-ios.log`). It starts Unity on
the iOS target, which the Xcode post-process needs; the first run imports the
whole project and takes a while. `ios-upload` runs, from the repository root:

```sh
xcodebuild -project build/ios/Unity-iPhone.xcodeproj -scheme Unity-iPhone -configuration Release \
  -destination 'generic/platform=iOS' -archivePath build/carrom.xcarchive \
  -allowProvisioningUpdates DEVELOPMENT_TEAM="$CARROM_APPLE_TEAM_ID" archive
xcodebuild -exportArchive -archivePath build/carrom.xcarchive -exportOptionsPlist build/ios-export.plist \
  -exportPath build/ios-export -allowProvisioningUpdates
```

with the App Store Connect key flags (`-authenticationKeyPath`,
`-authenticationKeyID`, `-authenticationKeyIssuerID`) when `ASC_KEY_PATH` is
set. `build/ios-export.plist` is `tool/ios-export.plist` with the team filled
in; its `destination = upload` sends the build to App Store Connect. The build
then appears in TestFlight after Apple's processing (10–30 minutes). Test it
there before submitting it for review.

Without Xcode 26, `tool/unity.sh ios` still exports, and Xcode 16.4 can archive
and run it on a device; only the upload is refused.

### Development builds

```sh
tool/unity.sh ios-dev sim                  # Simulator project -> build/ios-dev (no signing)
xcodebuild -project build/ios-dev/Unity-iPhone.xcodeproj -scheme Unity-iPhone -configuration Debug \
  -sdk iphonesimulator -destination 'platform=iOS Simulator,name=iPhone 16 Pro Max' \
  -derivedDataPath build/ios-dd build
xcrun simctl boot 'iPhone 16 Pro Max'; open -a Simulator
xcrun simctl install booted build/ios-dd/Build/Products/Debug-iphonesimulator/*.app
xcrun simctl launch booted in.vickyapp.carromguys
```

The Simulator build is for Apple-silicon Macs (LiveKit ships an arm64
Simulator library only, which the post-process links into UnityFramework:
Unity leaves the phone's library out of a Simulator export). For a phone,
`tool/unity.sh ios-dev` (with `CARROM_APPLE_TEAM_ID` set), then open
`build/ios-dev/Unity-iPhone.xcodeproj` in Xcode and Run. A development build
keeps the hidden server field (seven taps on the version in Settings); from a
phone, a laptop server is `http://<laptop's LAN address>:8080`.

## First test on a real iPhone

Only a device shows these; do them on the first TestFlight build:

- The first room asks for the microphone with the purpose string. Saying no
  still joins the room's voice, listening; tapping the mic then says to allow
  it in Settings.
- Voice both ways with an Android phone in the same room; muting and blocking
  a member silences them.
- The game's sounds play after leaving a room with voice, and after a call
  dropped (LiveKit's known iOS problem with platform audio).
- Sending the app to the background mid-call and back rejoins the voice.
- Haptics on a hit, the share sheet for a room invite, the safe area around
  the Dynamic Island, and an aim drag starting at the screen's bottom edge.
- The server log shows `platform=ios&build=<the build number>`.
- Report player reaches the admin dashboard; Block hides the name at once.
- Sign in with Apple (needs the server's `CARROM_APPLE_AUDIENCES`): Apple's
  sheet shows with no name or email requested; closing it says nothing; a new
  Apple ID answers the age gate once; deleting the app and installing it again,
  then Sign in with Apple, brings the same account back. A sheet that fails at
  once (error 1000) means the build lacks the Sign in with Apple entitlement or
  the App ID lacks the capability.
- A link code both ways with an Android phone: Account > Link another device
  shows a code with a countdown; the other phone's Account > I have a link code
  signs it in, names what it leaves behind when that has progress, and the
  first phone then says the account is on the other phone too.

## Server work this needs

The deployed server already takes everything above: `POST /support/reports`
accepts category `player`, the version gate takes `platform=ios`, and voice
tokens follow the `voice` flag. To be done on the server (chessmate-platform)
next, in order:

1. **Player reports with a subject.** A `POST /players/{public_id}/report
   {reason, room_id?, details?}` that stores the reported user's id (today it
   is inside the message text), a dashboard list grouped by reported player,
   and actions: rename, revoke voice, ban. Apple expects reports to be acted on.
2. **A server block list** (`GET /blocks`, `PUT/DELETE /blocks/{public_id}`),
   so a block survives a reinstall and another phone, and is enforced where
   the phone cannot: friend requests and room invites from a blocked player
   are refused, and room joins can warn. The client's `Blocklist` then syncs
   with it. Until then, put the inviter's `public_id` in a `room_invite`
   notification's data, so the phone can hide invites a blocked player sent
   before the block.
3. **Apple in-app purchase** (`/store/apple/verify` with the App Store Server
   API and its notifications) before `iap` may open on iOS; and a per-platform
   switch, written `false` for iOS in the config document before any client
   that reads it ships (unknown flags count as on).
4. **Sign in with Apple, link codes, and the deletion rules that come with
   them** (Apple's tokens revoked on deletion; a linked phone never undoes a
   deletion). The contract is `docs/api.md` (Accounts) and
   `docs/adr/0008-account-linking.md`.
5. **Push for iOS** (APNs through FCM or direct); the server sends FCM only.

## Later on iOS

StoreKit coin packs; AdMob on iOS (App
Tracking Transparency, `GADApplicationIdentifier`, SKAdNetwork IDs; never for
under-18 accounts without consent); Firebase on iOS (Remote Config, so
`voice_ios` and the rest reach iPhones, plus Crashlytics); push; Universal Links
for room invites; keeping the guest account in the Keychain so a reinstall
keeps it; iPad.
