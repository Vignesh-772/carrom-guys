# Rewarded ads: setup

Players may watch an ad for coins or a room card (ADR 0005). The client half
is built for both platforms, with no Unity plugin: on Android, AdMob and
Google's consent form (UMP) through `unity/Assets/Plugins/Android/Ads.androidlib`;
on the iPhone (from build 10; build 9 shipped without ads), the same two SDKs
through `unity/Assets/Plugins/iOS/CarromAds.mm`, with Apple's App Tracking
Transparency prompt, the SDKs arriving as Swift packages that the Xcode
post-process adds (`Editor/IosAdsProject.cs`). The server half is live and
the same for both. The owner's AdMob ids are in the app (`AdMobIds.Owner*`):
Android app `ca-app-pub-9895139429144805~3704187033` with rewarded unit
`ca-app-pub-9895139429144805/4634125324` (since 22 October 2026), iOS app
`ca-app-pub-9895139429144805~1222711540` with rewarded unit
`ca-app-pub-9895139429144805/3657303192` (since 31 October 2026).
Development builds still show only Google's test ads.

## How a reward travels

1. The player taps WATCH (in the shop, or under "Play with friends" while
   they have no room card).
2. The first tap of a session gathers Google's consent (UMP), before any ad
   is requested. Where the law requires it, Google's form appears. On the
   iPhone, an adult (age bracket `adult`) then sees Apple's tracking prompt,
   once per install, before the first ad is requested (below).
3. An ad is loaded. If none is available ("no fill"), no ticket is taken and
   the daily cap is untouched.
4. `POST /ads/ticket` returns a ticket. The ad is shown with AdMob's
   server-side verification (SSV): `user_id` is the player's public id and
   `custom_data` is the ticket.
5. If the player watches to the end, AdMob calls
   `GET https://api.vickyapp.in/carrom/v1/ads/ssv`. The server checks
   Google's signature and the ad unit, then credits `economy.ad_coins` or
   `economy.ad_room_cards` (`/app-config`). If the ad is closed early, the
   ticket is kept for the next try at the same reward.
6. The app reads `GET /wallet` 1, 3, 6, 11 and 19 seconds after the ad
   (a socket `wallet_update` also counts), and says "+50 coins!". If the
   credit has not appeared by then, it says the reward is on its way.

The SDK's own "rewarded" callback never credits anything. Only the server
credits, after AdMob's signed callback.

## What the owner supplies

| What | Looks like | Where it goes |
|---|---|---|
| AdMob publisher id | `pub-9895139429144805` | `site/public/app-ads.txt` (below) |
| AdMob app id, Android | `ca-app-pub-9895139429144805~3704187033` | `AdMobIds.OwnerAppIdAndroid`: every release carries it unless the build names another (`CARROM_ADMOB_APP_ID=…` or `-admobAppId …`). `CARROM_ADMOB_APP_ID=` (empty) builds a release without the ads SDK. |
| AdMob app id, iOS | `ca-app-pub-9895139429144805~1222711540` | `AdMobIds.OwnerAppIdIos`: every iPhone release carries it in Info.plist (`GADApplicationIdentifier`) unless the build names another (`CARROM_ADMOB_APP_ID_IOS=…` or `-admobAppId …`; never `CARROM_ADMOB_APP_ID`, which is Android's). `CARROM_ADMOB_APP_ID_IOS=` (empty) builds an iPhone release without the ads SDK. |
| Rewarded ad unit, Android | `ca-app-pub-9895139429144805/4634125324` | Compiled in (`AdMobIds.OwnerRewardedUnitAndroid`) and the template's default for Remote Config `admob_rewarded_unit_android` (the unit the app loads; change it there without a build). Also the admin dashboard's `ads.rewarded_ad_units` (the units whose callbacks the server credits): `4634125324`. |
| Rewarded ad unit, iOS | `ca-app-pub-9895139429144805/3657303192` | Compiled in (`AdMobIds.OwnerRewardedUnitIos`) and the template's default for Remote Config `admob_rewarded_unit_ios` (what an iPhone loads: the compiled one until its first fetch, and always before build 11, which brought Remote Config to the iPhone). Also the admin dashboard's `ads.rewarded_ad_units`: `3657303192`, beside Android's. |
| SSV callback URL | `https://api.vickyapp.in/carrom/v1/ads/ssv` | On every rewarded unit in AdMob (below), both platforms'. |
| Consent message | | AdMob → Privacy & messaging (below). |

One rewarded unit per platform is enough for both rewards. The server pays by
the ticket, not by the reward amount or item set in the AdMob console. A
second unit on one platform only splits AdMob's reports. Android and iOS are
separate apps in AdMob, so each has its own unit; AdMob serves a unit only to
its own app.

### In the AdMob console

1. **Apps → Add app → Android**, linked to the Play listing of
   `in.vickyapp.carromguys`. Note the app id. The iPhone is a second app:
   **Apps → Add app → iOS** (done on 31 October 2026). Link it to the App
   Store listing once the app is live there; until then AdMob may limit
   the ads it serves to it (app readiness, on the app's page).
2. **Ad units → Add → Rewarded**.
   - Reward amount 1, reward item `reward`. The server ignores both. Keep
     the item name to plain letters anyway: the server live today checks
     the signature over the callback still percent-encoded, so a space would
     fail every callback until the server track's Tink-parity fix is
     deployed.
   - **Server-side verification** is not on the app's page or the home
     dashboard: it is on the ad unit. Apps → the app → **Ad units** → click
     the unit's name → **Advanced settings** → the pencil beside
     **Server-side verification** → **Set up and verify callback URL**.
     Paste `https://api.vickyapp.in/carrom/v1/ads/ssv`, leave User ID and
     Custom data empty, press **Verify URL**, then **Use verified URL** and
     **Save**. AdMob will not save a URL that has not passed the check.
     The server answers the console's test with
     `200 {"credited": false, "reason": "no_ticket"}`, which is the
     expected result.
3. **Privacy & messaging → European regulations (GDPR):** create and
   publish a message for each app (Android and iOS), so that UMP can show it
   to players in the EEA, the UK and Switzerland. Add US state regulations
   too if wanted. Without a published message, those players never see a
   form, and the app can never ask Google for an ad for them.
   **Do not create an "IDFA explainer" (iOS) message.** The app shows Apple's
   tracking prompt itself, to adults only; a UMP IDFA message would make
   Google show the prompt too, to children and teens as well.
4. **Settings → Test devices:** add your own phones. An iPhone is added by
   its advertising identifier (IDFA), which iOS gives an app only after the
   phone allowed it to track: allow it on your own phone when Apple's prompt
   comes (or in Settings → Privacy & Security → Tracking). A real unit then
   serves them test ads. Never tap a live ad on your own phone: AdMob can
   suspend the account for invalid traffic.
5. **Blocking controls:** consider blocking sensitive categories
   (gambling, dating) account-wide. Children and teens are already limited
   by the request settings below.

### On the server's dashboard

- `ads.rewarded_ad_units` (added by the server release that checks the ad
  unit of each callback): list the rewarded unit(s), as
  `ca-app-pub-…/N` or just `N`: `4634125324` (Android) and `3657303192`
  (iOS). A callback from any other unit is not credited, and the app offers
  no ad from a unit the server would not credit, so an iPhone offers no ad
  until `3657303192` is in the list (as long as the list has any entry).
  While the list is empty, the server credits any unit and logs a warning on
  every callback. Fill it before launch.
- `flags.rewarded_ads`: switches every offer off without a build, on both
  platforms. From iPhone build 11, which fetches Remote Config, an empty
  `admob_rewarded_unit_ios` closes them on the iPhone alone; for builds 9
  and 10 this flag is the only remote off switch.
- `economy.ad_coins`, `economy.ad_room_cards`, `economy.ad_daily_cap`:
  what a watched ad pays, and how many a day. The app's words come from
  these values.

### In Firebase Remote Config

- `admob_rewarded_unit_android`: the unit an Android release loads. Empty
  hides the offers. A release refuses Google's sample ids, an id of the
  wrong shape, a unit from another AdMob account than the build's app id,
  and the iOS unit. Development builds always load Google's test unit,
  whatever is set here.
- `admob_rewarded_unit_ios`: the same for the iPhone, which refuses the
  Android unit. Fetched from build 11 (`CarromFirebase.mm`); builds 9 and 10
  have no Firebase and load the compiled default (the owner's iOS unit).

### app-ads.txt

The file is `site/public/app-ads.txt`, served at
`https://carrom-guys.web.app/app-ads.txt` once the site is deployed. AdMob
looks for it at the root of the developer website named in the store
listing, so the Play listing's website, and the App Store listing's
Marketing URL (shown as "Developer Website"), must be
`https://carrom-guys.web.app` (or the file must be copied to the root of
whatever site they name). One line covers both apps, as both are the same
publisher's:

```
google.com, pub-9895139429144805, DIRECT, f08c47fec0942fa0
```

Then check it under AdMob → Apps → app-ads.txt. Without it, AdMob limits
how many ads the app is served.

### In Play Console

- **App content → Ads:** "Yes, my app contains ads".
- **App content → Advertising ID:** Yes. The SDK adds the
  `com.google.android.gms.permission.AD_ID` permission. The uses are
  advertising and fraud prevention.
- **Data safety:** follow Google's AdMob disclosure guide. It covers device
  or other IDs (the advertising ID), app interactions, and diagnostics,
  collected and shared with Google for advertising, analytics and fraud
  prevention.
- **Target audience and content:** the app asks for an age bracket and
  accepts under-13 players. If the target audience includes children, the
  Families policy applies. AdMob is a Families self-certified ads SDK when
  it is configured with child-directed treatment, which the app does
  (below). Review whether the AD_ID permission is allowed for that
  audience.

### In App Store Connect

The App Privacy answers, the privacy policy, the review notes and the first
test on an iPhone are in `docs/ios-release.md` (iPhone ads, from build 10).

## What each build does

| Build | Ads SDK | Ad unit | Offers | A watched ad |
|---|---|---|---|---|
| Development, against the live server | Google's sample app id | Google's test unit | Shown | No ticket is taken (Google's test units never call any server back). The app shows "Test ad watched". |
| Development, against a laptop server with `ADS_SSV_MODE=insecure-dev` | Google's sample app id | Google's test unit | Shown | The app plays AdMob's callback itself (`DevSsv`), so the whole flow runs. |
| Editor, development | `FakeAdNetwork` (a two-second stand-in) | Google's test unit | Shown | As the line above. |
| Release, no `CARROM_ADMOB_APP_ID` | The owner's app id | as below | | |
| Release, `CARROM_ADMOB_APP_ID=` (empty) | Left out: no dependency, no manifest entry, no bridge | none | Hidden | The SDK crashes at launch without an app id, so a build without one leaves the SDK out entirely. |
| Release, Google's sample id | Refused: the build fails | | | Test ads in a release would never pay. |
| Release, real app id, no unit or a bad unit | Present | none | Hidden | |
| Release, real app id and a unit the server credits | Present | the owner's | Shown | Real ads, credited by the server's SSV. |
| iPhone, development (`tool/unity.sh ios-dev`) | Google's iOS sample app id | Google's iOS test unit (`ca-app-pub-3940256099942544/1712485313`) | Shown | As Android's development rows: no ticket against the live server ("Test ad watched"), the whole flow against a laptop server with `ADS_SSV_MODE=insecure-dev`. Apple's prompt shows as in a release. |
| iPhone release, no `CARROM_ADMOB_APP_ID_IOS` | The owner's iOS app id; the Google Mobile Ads 13.11.0 and UMP 3.1.0 Swift packages, linked into UnityFramework | the owner's iOS unit | Shown once the server lists `3657303192` | Real ads, credited by the server's SSV. |
| iPhone release, `CARROM_ADMOB_APP_ID_IOS=` (empty) | Left out: no packages, no `GADApplicationIdentifier`, no tracking prompt or purpose string, and `CarromAds.mm` compiles to stubs | none | Hidden | iOS build 9's state, should ads ever have to come out again. |
| iPhone release, Google's sample id or the Android app's | Refused: the export fails | | | |
| iPhone build 9 (made before this) | none | | Hidden | |

## Children and teens

The account's age bracket sets every ad request. Under DPDP s. 9(3)
(targeted ads to anyone under 18 are barred) and the privacy policy, minors
are never shown personalised ads.

| Bracket | UMP | Ad request |
|---|---|---|
| `under_13` | under the age of consent | `AgeRestrictedTreatment.CHILD`, child-directed (COPPA), under the age of consent, personalisation off, rated G |
| `under_18` | under the age of consent | `AgeRestrictedTreatment.TEEN`, under the age of consent, personalisation off, rated T |
| `adult` | normal consent | Unspecified, rated by the account's settings |
| missing or unknown | treated as `under_13` | |

These are product and legal choices. Change them in `AdsBridge.configuration`
(Android), `CarromAdsConfigure` in `CarromAds.mm` (iPhone) and `AdAudiences`;
tests pin the minors' rows on both.

### The iPhone's tracking prompt

Owner's decision, 31 October 2026: "try prompt; if they decline then go to
non-personalised ads" (`AdTracking`, `IosAdNetwork`).

| Who | Apple's prompt | Ad requests |
|---|---|---|
| `adult`, iOS has no answer yet | Once per install, on a tap of WATCH, after Google's consent and before the first ad request | As the answer below |
| `adult`, allowed tracking | | Personalised (in the EEA and UK only as far as Google's consent allows) |
| `adult`, said no, restricted (Screen Time, a managed phone), or no answer after the one prompt | Never again | Not personalised: publisher privacy state Disabled and the `npa=1` extra |
| `under_13`, `under_18`, missing or unknown | Never | The child or teen settings above, never personalised, even when an adult on the same iPhone allowed tracking |

Opening the shop never shows the prompt: until iOS has an answer for an
adult, the shop's preload waits for the tap. The prompt's text is
`IosBuild.TrackingUsage` (Info.plist `NSUserTrackingUsageDescription`); it
says the reward is the same either way, because App Review refuses a prompt
that pays for a yes (guideline 5.1.2(i)).

## Consent and Settings

Google's consent is brought up to date on the first WATCH of every session,
before any ad request. Opening the shop only preloads an ad for a player who
has already answered, and never shows the form. Where Google says the player
must be able to change their answer (the EEA and UK), Settings shows
**Privacy choices**, which opens Google's form, on both platforms. Google
answers that question once ads have asked it in the session (opening the
shop is enough), so the row may appear only after that. The privacy policy
promises this option. On the iPhone, the tracking answer is changed in iOS
Settings (Privacy & Security → Tracking, or the app's own page), not here.

## For telemetry

`AdFunnel.Step` (`Game/Services/Online/IRewardedAds.cs`) raises
`offer_shown`, `started`, `rewarded` (with `credited` or `pending`) and
`failed` (with the outcome, such as `no_fill`, `not_earned` or
`cap_reached`), each with the reward and the placement (`shop` or `rooms`).

## Checking a release

- Install the release and open the shop. The WATCH offers should appear
  once Remote Config and `/app-config` have loaded.
- Watch an ad to the end on a registered test device. The server log should
  show the SSV callback, and the coins should arrive within a few seconds.
  Watch the logs for `unknown_ad_unit`, `expired` and `bad_signature` after
  launch.
- Ads add `play-services-ads` 25.5.0 and `user-messaging-platform` 4.0.0,
  a few MB of APK. Loading an ad starts a WebView, so the app never preloads
  at launch or during a match.
- On the iPhone they add Google Mobile Ads 13.11.0 and UMP 3.1.0 (Swift
  packages, pinned exactly in `IosBuild.AdsPackages`; Xcode fetches them the
  first time it opens the exported project, so that needs the network), about
  6 MB of UnityFramework. The export's Info.plist has `GADApplicationIdentifier`,
  `GADDelayAppMeasurementInit`, `NSUserTrackingUsageDescription` and Google's
  SKAdNetwork ids (`Editor/SKAdNetworkItems.txt`, copied from Google's
  quick-start page with its date; copy it again when Google changes it).
- On an iPhone: an adult account's first WATCH shows Google's form (in the
  EEA and UK) and then Apple's prompt; a teen or child account never sees
  Apple's prompt. `IosAdsTests` pins which requests are personalised; the
  device only shows that the prompt comes at the right moment.
