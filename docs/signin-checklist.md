# Play Games sign-in: console checklist and logcat recipe

"Sign in with Play Games" is Google Play Games Services v2 (`play-services-games-v2` 22.1.0),
reached through `PlayGamesBridge.java` with no Unity plugin. The flow is: Play Games signs in
(`signIn()`), Play Games hands over a one-time server auth code (`requestServerSideAccess`),
and the server trades the code with Google (`POST /auth/exchange` or `/auth/link`, docs/api.md).

Most "sometimes it says cancelled" reports come from setup, not from players. Play Games v2 ends a
sign-in it will not even try with the same bare "not authenticated" answer it gives a player who
backs out. That happens with a signing key the console does not know, an account that is not a
tester while the configuration is unpublished, or an old Play Store. The app used to call all of
these "cancelled". It now tells them apart where it can (`PlayGamesFacts`) and logs every step,
so a logcat from a failing phone shows the real reason.

## 1. Console checklist

Package: `in.vickyapp.carromguys`. Google Cloud and Firebase project: `carrom-guys` (number
`382383627088`). The game's web OAuth client:
`382383627088-53mjtm70mq4g7pnhtc4b5uj98t0b9ai2.apps.googleusercontent.com` (`PlayGames.WebClientId`).

### Signing keys: one Android credential for each

Each build channel is signed by a different key. Play Games signs in only when the APK's SHA-1 is
on an Android credential of the Play Games project. A credential for only one key gives exactly
"works on one build, cancelled on another".

| Build | Signed by | SHA-1 | SHA-256 |
|---|---|---|---|
| `tool/unity.sh apk` (dev APK) | debug key, `~/.android/debug.keystore` | `FA:E9:1A:A7:16:01:60:60:0A:C2:4A:73:19:6D:04:A0:AC:03:0A:ED` | `E7:E3:8A:09:96:A1:00:9C:80:41:D9:20:4C:69:9E:E2:80:D6:09:58:1E:EE:A2:C1:8C:C4:81:0E:96:B1:E4:FD` |
| a universal APK built locally from the AAB | upload key (`CN=Carrom Guys, O=vickyapp`) | `92:D1:C6:38:FB:A9:E5:D4:83:02:E9:3C:AF:C3:77:D7:4B:2D:13:76` | `BB:74:68:FD:66:4F:F7:A5:50:C2:B3:20:9D:EA:73:B7:8E:3D:6E:0A:01:F3:50:65:30:5A:41:5B:7C:60:4C:19` |
| anything installed from Play (internal, closed, open test, production) | Play App Signing key | Play Console > Test and release > App integrity > App signing: "App signing key certificate" | same page |

The first two were read with `apksigner verify --print-certs` from `build/carrom-dev.apk` and
`build/apk8/universal.apk`. Only Play Console has the third.

- [ ] **Play Console > Play Games Services > Setup and management > Configuration > Credentials:**
      an **Android** credential for package `in.vickyapp.carromguys` with **each** of the three
      SHA-1s. Each one creates (or links) an Android OAuth client in the `carrom-guys` Cloud project.
- [ ] **Google Cloud console > APIs & Services > Credentials:** the three Android OAuth clients are
      there, each with the package and the right SHA-1. A client made by hand in another project
      does not count. It must be in the project the Play Games configuration is linked to.
- [ ] **Firebase console > Project settings > Your apps > Android app:** add all three SHA-1s (and
      SHA-256s). Play Games does not read this, but Google sign-in later will. Then download
      `google-services.json` again: today its `oauth_client` list is empty. After you replace
      `unity/Assets/google-services.json`, update `RemoteConfig.androidlib/res/values/firebase-ids.xml`
      to match (a test checks they are equal).

### The Play Games project itself

- [ ] **The Play Games project id.** `unity/Assets/Plugins/Android/PlayGames.androidlib/res/values/games-ids.xml`
      still says `382383627088` is "a placeholder until the console confirms it". Check the
      numeric id at the top of Play Games Services > Configuration. If it differs, put the right
      number in that file. Either way, take the word "placeholder" out of its comment. A wrong
      id fails every sign-in on every build (`APP_MISCONFIGURED`, 26508, or `GAME_NOT_FOUND`, 26509).
- [ ] **Game server credential.** Configuration > Credentials has a **Game server** credential
      linked to the web client above. The server's `CARROM_PLAY_GAMES_CLIENT_ID` must be that same
      client id, and `CARROM_PLAY_GAMES_CLIENT_SECRET` its secret. A probe of production shows that
      the id and secret are a valid pair. It does not show that they belong to this web client.
      If they belong to another one, every code is refused (`bad_identity`) on every build.
- [ ] **Testers, or publish.** While the Play Games configuration is unpublished, only accounts
      under Play Games Services > Testers can sign in. Everyone else gets the silent "not
      authenticated". Add every closed-test Google account there (the 12+ testers), or publish
      the configuration (Play Games Services > Publishing > Review and publish).
- [ ] **Google Cloud > APIs & Services > Library:** "Google Play Games Services API"
      (`games.googleapis.com`) is enabled in `carrom-guys`. The server reads `players/me` with it.
- [ ] **OAuth consent screen** of `carrom-guys`: publishing status "In production", or the test
      accounts are listed as test users. A consent screen in "Testing" can turn away accounts
      that are not listed.

## 2. Logcat recipe (any build, including release)

The app logs every sign-in step on one line beginning `[signin]` (Unity's tag), and the Java
bridge logs every Play Games answer under the tag `CarromPlayGames`. Both stay on in release
builds. Play Games' own reasons are in its debug log, which is off unless you switch it on:

```sh
adb shell setprop log.tag.Games DEBUG          # Play Games' own debug lines (until reboot)
adb logcat -c
# reproduce: open Profile and press "Sign in with Play Games"
adb logcat -v time | grep -E '\[signin\]|CarromPlayGames|PlayGamesServices|GamesApiManager'
adb shell setprop log.tag.Games INFO           # back to normal
```

Each `[signin]` line reads
`[signin] flow=<launch|button|sign_in> step=<check|sign_in|code|exchange|link|switch|update> outcome=<…> code=<…> ui=<yes|no> ms=<…> detail=<…>`.
The flow is what started the sign-in. `code` is Google's status code for Play Games' steps,
or the HTTP status for the server's steps. `ui=yes` means one of Google's own screens covered the
game during the step.

| What the log shows | What it means | What to fix |
|---|---|---|
| `step=sign_in outcome=cancelled ui=yes`, and Play Games says "Resolution attempt was canceled" | the player saw Google's screen and backed out | nothing |
| `step=sign_in outcome=failed` (`ui=no`, or `ui=yes` with the `CarromPlayGames` line's `away=` under 700 ms), and Play Games says "Failed to authenticate", "Resolution failed" or "Skipping it" | Play Games refused before the player could do anything | the SHA-1 of **this** build's key, the tester list or publishing, the project id |
| `outcome=misconfigured code=10` (`DEVELOPER_ERROR`) on `sign_in` or `code` | this build's key or package is not on an Android credential, or the web client is not this project's game server credential | Credentials, above |
| `outcome=misconfigured code=26508` / `26509` | wrong Play Games project id | `games-ids.xml` |
| `outcome=misconfigured code=26507` | licence check failed: the APK was not installed from Play | expected for sideloaded builds |
| `outcome=play_services_outdated`, or Play Games says "PlayStore is too old or not available" | old Google Play services or Play Store (the SDK skips sign-in below Play services 220812000 with Play Store below 82470600) | the app now offers the update; nothing in the console |
| `outcome=network` / `outcome=timeout` | Google did not answer | connection; it retries on the next press |
| `step=exchange` or `step=link outcome=bad_identity` (or `bad_identity_token`) twice in a row | Google refused two fresh codes: the server's client id or secret is not the web client's | the server's `CARROM_PLAY_GAMES_CLIENT_ID` / secret |
| `outcome=provider_unavailable code=503` | the server could not finish with Google (unreachable, or our client refused) | the server's log has Google's own words |
| `step=code outcome=failed detail=…already sent; asking again, forced` | Play Games handed back a code the phone had spent. It was not sent again, and Play Games was asked once more with `forceRefreshToken` | nothing, if the next `step=code` is `ok`. If it says `even when forced`, report it: it should not happen |

## 3. What the player reads

The owner should approve this wording. It lives in `PlayGamesAccount.Says` and `Friendly`.

| Outcome | Message |
|---|---|
| cancelled (the player backed out) | Play Games sign-in didn't finish. You can try again any time. |
| failed, not signed in | Couldn't sign in with Play Games. Try again, or keep playing as a guest. |
| misconfigured | Play Games sign-in isn't available for this version of the game yet. You can keep playing as a guest. |
| Play services or Play Store outdated | Update Google Play services to sign in with Play Games. (Google's update prompt opens.) |
| network | No connection. Check your internet and try again. |
| timeout | Play Games is taking too long to answer. Try again. |
| a second press while signing in | Signing in with Play Games… |
| server `provider_unavailable` | Play Games isn't answering right now. Try again in a minute. |
| server refused the code twice | Play Games couldn't confirm your account. Try again. |
| any other server code | Couldn't sign in with Play Games. Try again. (never the server's own text) |
| a phone with no account of its own could not reach Play Games | a popup, "Couldn't reach Play Games", with **Try again** and **Play as guest** |

## 4. For telemetry

`SignInLog.Reported` (`Game/Net/SignInLog.cs`) is raised with a `SignInOutcome` for every step:
`Flow`, `Step`, `Status`, `Classification` (one snake_case word), `Code`, `ServerCode`,
`ShownUi`, `ElapsedMs`, `IsFailure` and `Detail`. `Detail` is free text for the log: it can
carry the server's message, so trim it before you send it anywhere.
