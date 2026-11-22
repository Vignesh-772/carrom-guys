# Play listing — Carrom Guys (draft)

**Title** (30 max): `Carrom Guys: 3D Carrom Board` — 28 characters

**Short description** (80 max):
`Real 3D carrom: flick, pocket, win. Play the computer, friends, or online.` — 74 characters

**Full description**:

Carrom the way it feels on a real board — polished wood, powdered surface, the
click of coins, and a striker that goes exactly where you flick it.

• Real physics. Every coin slides, collides and drops into the pocket the way
  it would on a tournament board.
• Three games: Freestyle (points), Classic (your colour, cover the queen) and
  Disc Pool.
• Play the computer at five levels, pass the phone with 2 or 4 players, or play
  online in quick matches and private rooms with a code for your friends.
• Aim your way: slide the striker along the baseline and pull back to shoot,
  with a guide that shows where the striker meets the first coin.
• Beautiful strikers and boards to collect.
• No forced ads — watch a short ad only when you want free coins or room cards.

## Assets to produce
| Asset | Size | Source |
|---|---|---|
| Icon | 512×512 | render the striker face from `ProceduralTextures.StrikerTop` (to do) |
| Feature graphic | 1024×500 | board composite from `dotnet/Carrom.ArtPreview` + title |
| Phone screenshots | 1080×1920, 4–8 | dev APK on an emulator at 1080x1920 (ChessMate's recipe: `wm size 1080x1920`, density 420, `adb exec-out screencap`) |

Category: Games → Board. Contact email and website: https://carrom.vickyapp.in (privacy: /privacy-policy).

# App Store listing — Carrom Guys (iPhone, version 0.5.0, build 10)

As entered in App Store Connect on 22 November 2026. Only what the iPhone app
offers (no quick match or tournament teasers; PlatformRules), and no word of
Android, Google Play or Play Games.

**Promotional text** (170 max, 156):
`Real 3D carrom in your pocket: flick the striker, pocket the coins, cover the queen. Play the computer, pass the phone, or invite friends to a private room.`

**Description**:

Carrom the way it feels on a real board: polished wood, a powdered surface, the click of the coins, and a striker that goes exactly where you flick it.

• Real physics. Every coin slides, collides and drops into the pocket the way it would on a tournament board.
• Three games: Freestyle (points), Classic (your colour, cover the queen) and Disc Pool.
• Play the computer at five levels, or pass the phone with 2, 3 or 4 players.
• Journey: trick-shot stages, each teaching a new technique.
• Career: climb from the street to the championship against opponents with stories of their own.
• Play friends online in a private room with a code, and talk to them with voice chat. Your microphone stays off until you turn it on.
• Aim your way: slide the striker along the baseline and pull back to shoot, with a guide that shows where the striker meets the first coin.
• Strikers, boards and coin sets to collect with the coins you win.
• Nothing to buy, and no forced ads: watch a short ad only when you want free coins or a room card.

**Keywords** (100 max, 98): `carrom,carom,board game,striker,coins,queen,disc pool,friends,offline,multiplayer,3d,classic,india`

**Support URL**: https://carrom-guys.web.app/privacy-policy (its Contact section) ·
**Marketing URL**: https://carrom-guys.web.app (AdMob reads `app-ads.txt` there) ·
**Privacy policy URL**: https://carrom-guys.web.app/privacy-policy · **Copyright**: 2026 Vignesh S

**Screenshots**: `store/ios-screens/`, 1206×2622 (App Store Connect's "iPhone
with Dynamic Island, medium display" slot, scaled down for other iPhones),
rendered by `tool/unity.sh capture-ios` under the iPhone's rules. The shop is
left out: its capture forces the coin packs on, which an iPhone never shows.

**App Review notes**:

No sign-in is needed: the game makes a guest account the first time the player goes online (it asks the player's age once). Signing in with Apple is optional.

- Home > VS COMPUTER plays a full match offline. Home > TRAINING opens the Journey of trick-shot stages.
- Online > Create room opens a friends' room with a code; a second device joins with Join room and the code. In a room, the ⋮ on another player's portrait opens Report and Block; on Friends, tapping a face does the same.
- Voice chat in rooms asks for the microphone when the room opens and stays off until the player taps the mic.
- Shop > WATCH plays an optional video ad for coins (there are no purchases). An account whose age is 18 or over is asked Apple's tracking question once, just before its first ad; the reward is the same whatever the answer. Accounts under 18 are never asked and never get personalised ads. Ads come from Google AdMob; when it has none to give, the app says "No ad right now".
- Settings > Share usage and crash data turns off analytics and crash reports.
- Account > Delete account deletes the account.

**App Privacy**: the build 10 table in `docs/ios-release.md` (12 data types,
all linked, Device ID alone used for tracking), as the privacy manifest states it.

